using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Reforged.Simulation;

/// <summary>Runs an original mission script (Scripts/*.dll of the player's own install) without Windows or the original game:
/// an interpreter for the 32-bit code those libraries hold, in its own memory. The script can reach nothing but this memory
/// and the named functions its host answers. Every run with the same answers is the same, so a match with a script replays
/// exactly. A host function may stop the script (<see cref="Suspend"/>): Run returns, and Resume carries on after the call.</summary>
public sealed class MissionCpu
{
    private const uint HeapBase = 0x20000000,StackBase = 0x30000000,SystemBase = 0x40000000,ImportBase = 0xF0000000,Finished = 0xFFFFFFF0;
    private const int HeapSize = 0x400000,StackSize = 0x40000,SystemSize = 0x2000;
    private readonly byte[] _image,_heap = new byte[HeapSize],_stack = new byte[StackSize],_system = new byte[SystemSize];
    private readonly uint _base;
    private readonly Dictionary<string,uint> _exports = new(StringComparer.Ordinal);
    private readonly List<(string Name,int Arguments,Func<uint,uint>? System)> _imports = [];
    private readonly Dictionary<uint,uint> _blocks = [];
    private uint _heapTop = HeapBase+16;
    private readonly uint[] _r = new uint[8];
    private uint _ip;
    private bool _cf,_zf,_sf,_of,_pf,_df;
    private readonly double[] _st = new double[8]; private int _top; private uint _fpStatus,_fpControl = 0x27f;
    private readonly uint[] _tls = new uint[64]; private uint _tlsNext = 1;
    private bool _suspended;

    /// <summary>The interface object a script gets; it is only ever handed back to the host.</summary>
    public const uint InterfaceObject = SystemBase+0x1000;
    /// <summary>Answers a call: the function's plain name and the address of its first argument.</summary>
    public required Func<string,uint,uint> Host { get; init; }
    /// <summary>How many words the call under way takes: a few functions come in two forms.</summary>
    public int Arguments { get; private set; }
    public IEnumerable<string> HostFunctions => _imports.Where(i => i.System == null).Select(i => i.Name);
    public long Instructions { get; private set; }

    public MissionCpu(byte[] file)
    {
        int pe = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(0x3c)),optional = pe+24;
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at)); int W(int at) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
        if (file[0] != 'M' || U(pe) != 0x4550 || W(pe+4) != 0x14c) throw new InvalidDataException("Not a 32-bit mission script");
        _base = U(optional+28); _image = new byte[U(optional+56)];
        file.AsSpan(0,(int)U(optional+60)).CopyTo(_image);
        int sections = optional+W(pe+20);
        for (int i = 0; i < W(pe+6); i++)
        {
            int at = sections+i*40; int size = (int)Math.Min(U(at+16),Math.Max(U(at+8),U(at+16)));
            file.AsSpan((int)U(at+20),Math.Min(size,_image.Length-(int)U(at+12))).CopyTo(_image.AsSpan((int)U(at+12)));
        }
        _entry = _base+U(optional+16);
        uint exports = U(optional+96),imports = U(optional+104);
        uint I(uint rva) => BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan((int)rva));
        string S(uint rva) { int n = (int)rva; while (_image[n] != 0) n++; return Encoding.ASCII.GetString(_image,(int)rva,n-(int)rva); }
        for (uint i = 0; i < I(exports+24); i++)
            _exports[S(I(I(exports+32)+4*i))] = _base+I(I(exports+28)+4u*BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan((int)(I(exports+36)+2*i))));
        for (uint d = imports; I(d+12) != 0; d += 20)
        {
            bool game = S(I(d+12)).Equals("Rings.exe",StringComparison.OrdinalIgnoreCase);
            for (uint k = 0; I(I(d+16)+4*k) != 0; k++)
            {
                string name = S(I((I(d) != 0 ? I(d) : I(d+16))+4*k)+2);
                uint slot = I(d+16)+4*k;
                BinaryPrimitives.WriteUInt32LittleEndian(_image.AsSpan((int)slot),ImportBase+16u*(uint)_imports.Count);
                _imports.Add(game ? (Plain(name),CountArguments(name),null) : SystemFunction(name));
            }
        }
        _r[4] = StackBase+StackSize-0x100;
        Write32(SystemBase,0xffffffff); Write32(SystemBase+0x18,SystemBase);
    }

    private readonly uint _entry;
    private bool _started;

    /// <summary>Starts the library itself (its static objects), once.</summary>
    public void Start() { if (_started) return; _started = true; Call(_entry,_base,1,0); if (_suspended) throw new InvalidOperationException("A mission script stopped while loading"); }

    public bool Has(string export) => _exports.ContainsKey(export);

    /// <summary>Calls an exported function. False when the script was suspended on the way.</summary>
    public bool Invoke(string export,params uint[] arguments) => Call(_exports[export],arguments);

    private bool Call(uint address,params uint[] arguments)
    {
        if (_suspended) throw new InvalidOperationException("The mission script is waiting");
        _r[4] = StackBase+StackSize-0x100; _top = 0;
        for (int i = arguments.Length-1; i >= 0; i--) Push(arguments[i]);
        Push(Finished); _ip = address;
        return Run();
    }

    /// <summary>Called by a host function: the script stops once that function has returned.</summary>
    public void Suspend() => _suspended = true;
    public bool Resume() { if (!_suspended) throw new InvalidOperationException("The mission script is not waiting"); _suspended = false; return Run(); }
    public bool Waiting => _suspended;

    // ---- Names ------------------------------------------------------------------------------------------------------

    private static string Plain(string mangled) => mangled.StartsWith('?') ? mangled[1..mangled.IndexOf('@')] : mangled;

    /// <summary>How many words a mangled member function takes: every parameter the interface uses is one word.</summary>
    public static int CountArguments(string mangled)
    {
        int at = mangled.IndexOf("@@QAE",StringComparison.Ordinal); if (at < 0) return 0;
        string s = mangled[(at+5)..]; int i = 0,count = 0;
        void Type(bool counts)
        {
            if (counts) count++;
            switch (s[i])
            {
                case '_': i += 2; break;
                case 'A' or 'P': i += 2; Type(false); break; // reference or pointer, its qualifier, then the type
                case 'W': i += 2; Named(); break;
                case 'V' or 'U': i++; Named(); break;
                default: i++; break; // a plain type, or a digit: an earlier parameter's type again
            }
        }
        void Named() { i = s.IndexOf("@@",i,StringComparison.Ordinal)+2; }
        Type(false); // the result
        if (s[i] == 'X') return 0;
        while (i < s.Length && s[i] is not ('@' or 'Z')) Type(true);
        return count;
    }

    // ---- The few system functions the language's runtime asks for ----------------------------------------------------

    private (string,int,Func<uint,uint>?) SystemFunction(string name)
    {
        uint A(uint at,int n) => Read32(at+4u*(uint)n);
        return name switch
        {
            "HeapCreate" => (name,3,_ => 0x1234),"HeapDestroy" => (name,1,_ => 1),
            "HeapAlloc" => (name,3,a => Allocate(A(a,2))),"HeapFree" => (name,3,_ => 1),
            "HeapSize" => (name,3,a => _blocks.GetValueOrDefault(A(a,2))),
            "HeapReAlloc" => (name,4,a => { uint old = A(a,2),size = A(a,3),made = Allocate(size); for (uint i = 0; i < Math.Min(size,_blocks.GetValueOrDefault(old)); i++) Write8(made+i,Read8(old+i)); return made; }),
            "VirtualAlloc" => (name,4,a => A(a,0) != 0 ? A(a,0) : Allocate(A(a,1))),"VirtualFree" => (name,3,_ => 1),"VirtualProtect" => (name,4,_ => 1),"VirtualQuery" => (name,3,_ => 0),
            "TlsAlloc" => (name,0,_ => _tlsNext++),"TlsGetValue" => (name,1,a => _tls[A(a,0)&63]),"TlsSetValue" => (name,2,a => { _tls[A(a,0)&63] = A(a,1); return 1; }),"TlsFree" => (name,1,_ => 1),
            "GetVersionExA" => (name,1,a => { uint p = A(a,0); Write32(p+4,5); Write32(p+8,1); Write32(p+12,2600); Write32(p+16,2); return 1; }),
            "GetCommandLineA" => (name,0,_ => Text("script")),"GetEnvironmentStringsW" => (name,0,_ => 0),"GetEnvironmentStrings" => (name,0,_ => Text("")),
            "FreeEnvironmentStringsW" or "FreeEnvironmentStringsA" => (name,1,_ => 1),
            "GetModuleFileNameA" => (name,3,a => { uint p = A(a,1); foreach (byte b in "script\0"u8) Write8(p++,b); return 6; }),
            "GetStartupInfoA" => (name,1,a => { for (uint i = 0; i < 68; i += 4) Write32(A(a,0)+i,0); return 0; }),
            "GetFileType" => (name,1,_ => 2),"GetStdHandle" => (name,1,_ => 7),"SetHandleCount" => (name,1,a => A(a,0)),"SetStdHandle" => (name,2,_ => 1),
            "GetACP" => (name,0,_ => 1252),"GetOEMCP" => (name,0,_ => 437),"GetCPInfo" => (name,2,a => { Write32(A(a,1),1); Write32(A(a,1)+4,'?'); return 1; }),
            "GetStringTypeA" => (name,5,_ => 0),"GetStringTypeW" => (name,4,_ => 0),"LCMapStringA" or "LCMapStringW" => (name,6,_ => 0),
            "GetLocaleInfoA" => (name,4,_ => 0),"GetModuleHandleA" => (name,1,a => A(a,0) == 0 ? _base : 0x7c800000),"GetProcAddress" => (name,2,_ => 0),"LoadLibraryA" => (name,1,_ => 0),
            "GetCurrentThreadId" or "GetCurrentProcessId" or "GetTickCount" or "GetCurrentProcess" => (name,0,_ => 1),
            "GetSystemTimeAsFileTime" or "QueryPerformanceCounter" => (name,1,a => { Write32(A(a,0),1); Write32(A(a,0)+4,1); return 1; }),
            "GetLastError" => (name,0,_ => 0),"SetLastError" or "SetErrorMode" => (name,1,_ => 0),"GetSystemInfo" => (name,1,a => { Write32(A(a,0)+4,4096); return 0; }),
            "InitializeCriticalSection" or "EnterCriticalSection" or "LeaveCriticalSection" or "DeleteCriticalSection" => (name,1,_ => 0),
            "InterlockedExchange" => (name,2,a => { uint was = Read32(A(a,0)); Write32(A(a,0),A(a,1)); return was; }),
            "InterlockedIncrement" => (name,1,a => { uint v = Read32(A(a,0))+1; Write32(A(a,0),v); return v; }),"InterlockedDecrement" => (name,1,a => { uint v = Read32(A(a,0))-1; Write32(A(a,0),v); return v; }),
            "GetCurrentDirectoryA" => (name,2,a => { Write8(A(a,1),(byte)0x43); Write8(A(a,1)+1,0); return 1; }),
            "RaiseException" => (name,4,_ => 0),"RtlUnwind" => (name,4,_ => 0),"IsDebuggerPresent" => (name,0,_ => 0),"OutputDebugStringA" => (name,1,_ => 0),"UnhandledExceptionFilter" => (name,1,_ => 0),
            "MultiByteToWideChar" => (name,6,a => { uint from = A(a,2),to = A(a,4); int n = (int)A(a,3); if (n < 0) { n = 0; while (Read8(from+(uint)n) != 0) n++; n++; }
                if (A(a,5) != 0) for (uint i = 0; i < n; i++) Write16(to+2*i,Read8(from+i)); return (uint)n; }),
            "WideCharToMultiByte" => (name,8,a => { uint from = A(a,2),to = A(a,4); int n = (int)A(a,3); if (n < 0) { n = 0; while (Read16(from+2u*(uint)n) != 0) n++; n++; }
                if (A(a,5) != 0) for (uint i = 0; i < n; i++) Write8(to+i,(byte)Read16(from+2*i)); return (uint)n; }),
            _ => (name,0,_ => throw new NotSupportedException("A mission script called "+name)),
        };
    }

    public uint Allocate(uint size)
    {
        uint at = _heapTop; _heapTop += (Math.Max(size,1)+23)&~15u;
        if (_heapTop >= HeapBase+HeapSize) throw new InvalidOperationException("The mission script ran out of memory");
        _blocks[at] = size; return at;
    }

    private uint Text(string text) { uint at = Allocate((uint)text.Length+2); for (int i = 0; i < text.Length; i++) Write8(at+(uint)i,(byte)text[i]); return at; }

    // ---- Memory -----------------------------------------------------------------------------------------------------

    private Span<byte> At(uint address,int size)
    {
        if (address >= _base && address-_base+(uint)size <= _image.Length) return _image.AsSpan((int)(address-_base),size);
        if (address >= StackBase && address-StackBase+(uint)size <= StackSize) return _stack.AsSpan((int)(address-StackBase),size);
        if (address >= HeapBase && address-HeapBase+(uint)size <= HeapSize) return _heap.AsSpan((int)(address-HeapBase),size);
        if (address >= SystemBase && address-SystemBase+(uint)size <= SystemSize) return _system.AsSpan((int)(address-SystemBase),size);
        throw new AccessViolationException($"The mission script touched {address:x8} at {_ip:x8}");
    }
    public byte Read8(uint a) => At(a,1)[0];
    public uint Read16(uint a) => BinaryPrimitives.ReadUInt16LittleEndian(At(a,2));
    public uint Read32(uint a) => BinaryPrimitives.ReadUInt32LittleEndian(At(a,4));
    public float ReadFloat(uint a) => BinaryPrimitives.ReadSingleLittleEndian(At(a,4));
    public void Write8(uint a,byte v) => At(a,1)[0] = v;
    public void Write16(uint a,uint v) => BinaryPrimitives.WriteUInt16LittleEndian(At(a,2),(ushort)v);
    public void Write32(uint a,uint v) => BinaryPrimitives.WriteUInt32LittleEndian(At(a,4),v);
    public void WriteFloat(uint a,float v) => BinaryPrimitives.WriteSingleLittleEndian(At(a,4),v);

    private void Push(uint v) { _r[4] -= 4; Write32(_r[4],v); }
    private uint Pop() { uint v = Read32(_r[4]); _r[4] += 4; return v; }

    // ---- The interpreter ---------------------------------------------------------------------------------------------

    private uint _segment; private int _size,_mod,_reg,_rm; private uint _ea; private bool _repeat,_repeatNot;
    private byte Fetch8() { byte v = Read8(_ip); _ip++; return v; }
    private uint Fetch32() { uint v = Read32(_ip); _ip += 4; return v; }
    private uint Fetch(int size) { if (size == 1) return Fetch8(); if (size == 4) return Fetch32(); uint v = Read16(_ip); _ip += 2; return v; }
    private static uint Extend(uint v,int size) => size switch { 1 => (uint)(sbyte)v,2 => (uint)(short)v,_ => v };
    private static uint Mask(int size) => size switch { 1 => 0xff,2 => 0xffff,_ => 0xffffffff };
    private static uint Sign(int size) => size switch { 1 => 0x80,2 => 0x8000,_ => 0x80000000 };

    private uint Register(int n,int size) => size switch { 1 => n < 4 ? _r[n]&0xff : _r[n-4] >> 8 & 0xff,2 => _r[n]&0xffff,_ => _r[n] };
    private void SetRegister(int n,int size,uint v)
    {
        if (size == 4) _r[n] = v;
        else if (size == 2) _r[n] = _r[n]&0xffff0000|v&0xffff;
        else if (n < 4) _r[n] = _r[n]&0xffffff00|v&0xff;
        else _r[n-4] = _r[n-4]&0xffff00ff|(v&0xff) << 8;
    }
    private uint Load(uint a,int size) => size switch { 1 => Read8(a),2 => Read16(a),_ => Read32(a) };
    private void Store(uint a,int size,uint v) { if (size == 1) Write8(a,(byte)v); else if (size == 2) Write16(a,v); else Write32(a,v); }

    private void ModRm()
    {
        byte m = Fetch8(); _mod = m >> 6; _reg = m >> 3 & 7; _rm = m&7;
        if (_mod == 3) return;
        uint a;
        if (_rm == 4)
        {
            byte sib = Fetch8(); int index = sib >> 3 & 7,from = sib&7;
            a = from == 5 && _mod == 0 ? Fetch32() : _r[from];
            if (index != 4) a += _r[index] << (sib >> 6);
        }
        else a = _rm == 5 && _mod == 0 ? Fetch32() : _r[_rm];
        if (_mod == 1) a += (uint)(sbyte)Fetch8(); else if (_mod == 2) a += Fetch32();
        _ea = a+_segment;
    }
    private uint GetRm(int size) => _mod == 3 ? Register(_rm,size) : Load(_ea,size);
    private void SetRm(int size,uint v) { if (_mod == 3) SetRegister(_rm,size,v); else Store(_ea,size,v); }

    private void Logic(uint v,int size) { v &= Mask(size); _cf = _of = false; _zf = v == 0; _sf = (v&Sign(size)) != 0; _pf = (BitOperations.PopCount(v&0xff)&1) == 0; }
    private uint Add(uint a,uint b,int size,bool carry)
    {
        ulong sum = (ulong)(a&Mask(size))+(b&Mask(size))+(carry ? 1u : 0); uint r = (uint)sum&Mask(size);
        Logic(r,size); _cf = sum > Mask(size); _of = ((a^r)&(b^r)&Sign(size)) != 0; return r;
    }
    private uint Subtract(uint a,uint b,int size,bool borrow)
    {
        a &= Mask(size); b &= Mask(size); ulong take = (ulong)b+(borrow ? 1u : 0); uint r = (uint)(a-take)&Mask(size);
        Logic(r,size); _cf = a < take; _of = ((a^b)&(a^r)&Sign(size)) != 0; return r;
    }
    private uint Arithmetic(int kind,uint a,uint b,int size)
    {
        switch (kind)
        {
            case 0: return Add(a,b,size,false);
            case 1: { uint r = a|b; Logic(r,size); return r; }
            case 2: return Add(a,b,size,_cf);
            case 3: return Subtract(a,b,size,_cf);
            case 4: { uint r = a&b; Logic(r,size); return r; }
            case 5: case 7: return Subtract(a,b,size,false);
            default: { uint r = a^b; Logic(r,size); return r; }
        }
    }
    private uint Shift(int kind,uint v,int n,int size)
    {
        n &= 31; if (n == 0) return v; int bits = size*8; v &= Mask(size); uint r;
        switch (kind)
        {
            case 0: n %= bits; r = n == 0 ? v : (v << n|v >> (bits-n))&Mask(size); _cf = (r&1) != 0; return r;
            case 1: n %= bits; r = n == 0 ? v : (v >> n|v << (bits-n))&Mask(size); _cf = (r&Sign(size)) != 0; return r;
            case 2: r = v; for (int i = 0; i < n; i++) { bool c = (r&Sign(size)) != 0; r = (r << 1|(_cf ? 1u : 0))&Mask(size); _cf = c; } return r;
            case 3: r = v; for (int i = 0; i < n; i++) { bool c = (r&1) != 0; r = r >> 1|(_cf ? Sign(size) : 0); _cf = c; } return r;
            case 5: { bool c = n <= bits && (v >> (n-1)&1) != 0; r = n >= bits ? 0 : v >> n; Logic(r,size); _cf = c; _of = (v&Sign(size)) != 0; return r; }
            case 7: { int s = (int)Extend(v,size); bool c = (s >> Math.Min(n-1,31)&1) != 0; r = (uint)(s >> Math.Min(n,31))&Mask(size); Logic(r,size); _cf = c; return r; }
            default: { bool c = n <= bits && (v >> (bits-n)&1) != 0; r = n >= bits ? 0 : v << n&Mask(size); Logic(r,size); _cf = c; _of = c != ((r&Sign(size)) != 0); return r; }
        }
    }
    private bool Condition(int c)
    {
        bool v = (c >> 1) switch { 0 => _of,1 => _cf,2 => _zf,3 => _cf || _zf,4 => _sf,5 => _pf,6 => _sf != _of,_ => _zf || _sf != _of };
        return (c&1) != 0 ? !v : v;
    }

    private bool Run()
    {
        long limit = Instructions+200_000_000;
        while (true)
        {
            if (_ip == Finished) return true;
            if (_ip >= ImportBase)
            {
                var import = _imports[(int)((_ip-ImportBase)/16)]; uint back = Pop(),arguments = _r[4];
                _ip = back; // so an error names the caller
                Arguments = import.Arguments; uint result = import.System is { } system ? system(arguments) : Host(import.Name,arguments);
                _r[4] = arguments+4u*(uint)import.Arguments; _r[0] = result;
                if (_suspended) return false;
                continue;
            }
            if (++Instructions > limit) throw new InvalidOperationException($"The mission script does not end (at {_ip:x8})");
            Trace[(int)(Instructions&31)] = _ip; Step();
        }
    }
    public readonly uint[] Trace = new uint[32];

    private void Step()
    {
        uint start = _ip; _segment = 0; _size = 4; _repeat = _repeatNot = false;
        byte op = Fetch8();
        while (true)
        {
            if (op == 0x64) _segment = SystemBase; else if (op == 0x66) _size = 2; else if (op == 0xf3) _repeat = true; else if (op == 0xf2) _repeatNot = true;
            else if (op is not (0x2e or 0x3e or 0x26 or 0x36)) break;
            op = Fetch8();
        }
        int size = _size;
        if (op < 0x40 && (op&7) < 6)
        {
            int kind = op >> 3,form = op&7; if ((form&1) == 0) size = 1;
            if (form < 2) { ModRm(); uint r = Arithmetic(kind,GetRm(size),Register(_reg,size),size); if (kind != 7) SetRm(size,r); }
            else if (form < 4) { ModRm(); uint r = Arithmetic(kind,Register(_reg,size),GetRm(size),size); if (kind != 7) SetRegister(_reg,size,r); }
            else { uint r = Arithmetic(kind,Register(0,size),Fetch(size),size); if (kind != 7) SetRegister(0,size,r); }
            return;
        }
        switch (op)
        {
            case >= 0x40 and < 0x50:
            {
                bool c = _cf; int n = op&7; uint r = op < 0x48 ? Add(Register(n,size),1,size,false) : Subtract(Register(n,size),1,size,false); SetRegister(n,size,r); _cf = c; return;
            }
            case >= 0x50 and < 0x58: Push(_r[op&7]); return;
            case >= 0x58 and < 0x60: { uint v = Pop(); _r[op&7] = v; return; }
            case 0x68: Push(Extend(Fetch(size),size)); return;
            case 0x6a: Push((uint)(sbyte)Fetch8()); return;
            case 0x69: case 0x6b:
            {
                ModRm(); long a = (int)Extend(GetRm(size),size),b = op == 0x6b ? (sbyte)Fetch8() : (int)Extend(Fetch(size),size); long r = a*b; SetRegister(_reg,size,(uint)r); _cf = _of = r != (int)Extend((uint)r,size); return;
            }
            case >= 0x70 and < 0x80: { int to = (sbyte)Fetch8(); if (Condition(op&15)) _ip += (uint)to; return; }
            case 0x80: case 0x81: case 0x83:
            {
                if (op == 0x80) size = 1; ModRm(); uint b = op == 0x81 ? Fetch(size) : (uint)(sbyte)Fetch8(); int kind = _reg; uint r = Arithmetic(kind,GetRm(size),b,size); if (kind != 7) SetRm(size,r); return;
            }
            case 0x84: case 0x85: if (op == 0x84) size = 1; ModRm(); Logic(GetRm(size)&Register(_reg,size),size); return;
            case 0x86: case 0x87: { if (op == 0x86) size = 1; ModRm(); uint a = GetRm(size); SetRm(size,Register(_reg,size)); SetRegister(_reg,size,a); return; }
            case 0x88: case 0x89: if (op == 0x88) size = 1; ModRm(); SetRm(size,Register(_reg,size)); return;
            case 0x8a: case 0x8b: if (op == 0x8a) size = 1; ModRm(); SetRegister(_reg,size,GetRm(size)); return;
            case 0x8d: ModRm(); _r[_reg] = _ea; return;
            case 0x8f: { uint v = Pop(); ModRm(); SetRm(4,v); return; }
            case 0x90: return;
            case > 0x90 and < 0x98: { uint a = _r[0]; _r[0] = _r[op&7]; _r[op&7] = a; return; }
            case 0x98: if (size == 2) SetRegister(0,2,(uint)(sbyte)_r[0]); else _r[0] = (uint)(short)_r[0]; return;
            case 0x99: _r[2] = (int)_r[0] < 0 ? 0xffffffff : 0; return;
            case 0x9b: return;
            case 0x9c: Push((_cf ? 1u : 0)|2|(_pf ? 4u : 0)|(_zf ? 64u : 0)|(_sf ? 128u : 0)|(_df ? 1024u : 0)|(_of ? 2048u : 0)); return;
            case 0x9d: { uint f = Pop(); _cf = (f&1) != 0; _pf = (f&4) != 0; _zf = (f&64) != 0; _sf = (f&128) != 0; _df = (f&1024) != 0; _of = (f&2048) != 0; return; }
            case 0x9e: { uint f = _r[0] >> 8; _cf = (f&1) != 0; _pf = (f&4) != 0; _zf = (f&64) != 0; _sf = (f&128) != 0; return; }
            case 0xa0: _r[0] = _r[0]&0xffffff00|Read8(Fetch32()+_segment); return;
            case 0xa1: SetRegister(0,size,Load(Fetch32()+_segment,size)); return;
            case 0xa2: Write8(Fetch32()+_segment,(byte)_r[0]); return;
            case 0xa3: Store(Fetch32()+_segment,size,_r[0]); return;
            case 0xa4: case 0xa5: case 0xaa: case 0xab: case 0xac: case 0xad: case 0xa6: case 0xa7: case 0xae: case 0xaf: Strings(op,(op&1) == 0 ? 1 : size); return;
            case 0xa8: Logic(_r[0]&Fetch8(),1); return;
            case 0xa9: Logic(_r[0]&Fetch(size),size); return;
            case >= 0xb0 and < 0xb8: SetRegister(op&7,1,Fetch8()); return;
            case >= 0xb8 and < 0xc0: SetRegister(op&7,size,Fetch(size)); return;
            case 0xc0: case 0xc1: { if (op == 0xc0) size = 1; ModRm(); int n = Fetch8(); SetRm(size,Shift(_reg,GetRm(size),n,size)); return; }
            case 0xd0: case 0xd1: if (op == 0xd0) size = 1; ModRm(); SetRm(size,Shift(_reg,GetRm(size),1,size)); return;
            case 0xd2: case 0xd3: if (op == 0xd2) size = 1; ModRm(); SetRm(size,Shift(_reg,GetRm(size),(int)(_r[1]&31),size)); return;
            case 0xc2: { uint n = Fetch(2); _ip = Pop(); _r[4] += n; return; }
            case 0xc3: _ip = Pop(); return;
            case 0xc6: case 0xc7: if (op == 0xc6) size = 1; ModRm(); SetRm(size,Fetch(size)); return;
            case 0xc9: _r[4] = _r[5]; _r[5] = Pop(); return;
            case >= 0xd8 and < 0xe0: Float(op); return;
            case 0xe3: { int to = (sbyte)Fetch8(); if (_r[1] == 0) _ip += (uint)to; return; }
            case 0xe8: { uint to = Fetch32(); Push(_ip); _ip += to; return; }
            case 0xe9: { uint to = Fetch32(); _ip += to; return; }
            case 0xeb: { int to = (sbyte)Fetch8(); _ip += (uint)to; return; }
            case 0xf5: _cf = !_cf; return; case 0xf8: _cf = false; return; case 0xf9: _cf = true; return; case 0xfc: _df = false; return; case 0xfd: _df = true; return;
            case 0xf6: case 0xf7: Group3(op == 0xf6 ? 1 : size); return;
            case 0xfe: case 0xff: Group5(op == 0xfe ? 1 : size); return;
            case 0x0f: Extended(size); return;
        }
        throw new NotSupportedException($"Mission script instruction {op:x2} at {start:x8}");
    }

    private void Group3(int size)
    {
        ModRm(); uint v = GetRm(size);
        switch (_reg)
        {
            case 0: case 1: Logic(v&Fetch(size),size); return;
            case 2: SetRm(size,~v); return;
            case 3: { uint r = Subtract(0,v,size,false); SetRm(size,r); return; }
            case 4: case 5:
            {
                if (size == 1) { uint r = _reg == 4 ? (_r[0]&0xff)*(v&0xff) : (uint)((sbyte)_r[0]*(sbyte)v); SetRegister(0,2,r); _cf = _of = r >> 8 != 0; return; }
                ulong p = _reg == 4 ? (ulong)Register(0,size)*v : (ulong)((long)(int)Extend(Register(0,size),size)*(int)Extend(v,size));
                SetRegister(0,size,(uint)p); SetRegister(2,size,(uint)(p >> size*8)); _cf = _of = _reg == 4 ? (uint)(p >> size*8) != 0 : (long)p != (int)Extend((uint)p,size); return;
            }
            default:
            {
                if ((v&Mask(size)) == 0) throw new DivideByZeroException($"Mission script at {_ip:x8}");
                if (size != 4) throw new NotSupportedException($"Mission script narrow division at {_ip:x8}");
                if (_reg == 6) { ulong n = (ulong)_r[2] << 32|_r[0]; _r[0] = (uint)(n/v); _r[2] = (uint)(n%v); }
                else { long n = (long)((ulong)_r[2] << 32|_r[0]); _r[0] = (uint)(n/(int)v); _r[2] = (uint)(n%(int)v); }
                return;
            }
        }
    }

    private void Group5(int size)
    {
        ModRm(); uint v = GetRm(size);
        switch (_reg)
        {
            case 0: { bool c = _cf; uint r = Add(v,1,size,false); SetRm(size,r); _cf = c; return; }
            case 1: { bool c = _cf; uint r = Subtract(v,1,size,false); SetRm(size,r); _cf = c; return; }
            case 2: Push(_ip); _ip = v; return;
            case 4: _ip = v; return;
            case 6: Push(v); return;
        }
        throw new NotSupportedException($"Mission script group 5/{_reg} at {_ip:x8}");
    }

    private void Extended(int size)
    {
        byte op = Fetch8();
        switch (op)
        {
            case >= 0x80 and < 0x90: { uint to = Fetch32(); if (Condition(op&15)) _ip += to; return; }
            case >= 0x90 and < 0xa0: ModRm(); SetRm(1,Condition(op&15) ? 1u : 0); return;
            case >= 0x40 and < 0x50: ModRm(); { uint v = GetRm(size); if (Condition(op&15)) SetRegister(_reg,size,v); } return;
            case 0xb6: case 0xb7: ModRm(); SetRegister(_reg,size,GetRm(op == 0xb6 ? 1 : 2)); return;
            case 0xbe: case 0xbf: ModRm(); SetRegister(_reg,size,Extend(GetRm(op == 0xbe ? 1 : 2),op == 0xbe ? 1 : 2)); return;
            case 0xaf: { ModRm(); long r = (long)(int)Extend(Register(_reg,size),size)*(int)Extend(GetRm(size),size); SetRegister(_reg,size,(uint)r); _cf = _of = r != (int)Extend((uint)r,size); return; }
            case 0xa2: _r[0] = _r[1] = _r[2] = _r[3] = 0; return;
            // The runtime only tries these to learn whether the processor has them; cpuid says it has not.
            case 0xae: ModRm(); if (_reg == 3) Write32(_ea,0x1f80); return;
            case 0x10: case 0x11: case 0x28: case 0x57: case 0x5e: ModRm(); return;
            case 0xa3: ModRm(); _cf = (GetRm(size) >> (int)(Register(_reg,size)&31)&1) != 0; return;
            case 0xab: { ModRm(); int n = (int)(Register(_reg,size)&31); uint v = GetRm(size); _cf = (v >> n&1) != 0; SetRm(size,v|1u << n); return; }
            case 0xa4: case 0xa5: case 0xac: case 0xad:
            {
                ModRm(); int n = ((op&1) == 0 ? Fetch8() : (int)_r[1])&31; if (n == 0) return; uint a = GetRm(4),b = _r[_reg]; bool left = op < 0xa8;
                uint r = left ? a << n|b >> (32-n) : a >> n|b << (32-n); bool c = left ? (a >> (32-n)&1) != 0 : (a >> (n-1)&1) != 0; Logic(r,4); _cf = c; SetRm(4,r); return;
            }
        }
        throw new NotSupportedException($"Mission script instruction 0f {op:x2} at {_ip:x8}");
    }

    private void Strings(byte op,int size)
    {
        uint step = _df ? (uint)-size : (uint)size; bool loop = _repeat || _repeatNot,compare = op is 0xa6 or 0xa7 or 0xae or 0xaf;
        while (!loop || _r[1] != 0)
        {
            switch (op&0xfe)
            {
                case 0xa4: Store(_r[7],size,Load(_r[6],size)); _r[6] += step; _r[7] += step; break;
                case 0xaa: Store(_r[7],size,_r[0]); _r[7] += step; break;
                case 0xac: SetRegister(0,size,Load(_r[6],size)); _r[6] += step; break;
                case 0xa6: Subtract(Load(_r[6],size),Load(_r[7],size),size,false); _r[6] += step; _r[7] += step; break;
                default: Subtract(Register(0,size),Load(_r[7],size),size,false); _r[7] += step; break;
            }
            if (!loop) return;
            _r[1]--;
            if (compare && (_repeat ? !_zf : _zf)) return;
        }
    }

    // ---- Floating point ----------------------------------------------------------------------------------------------

    private double St(int n) => _st[(_top+n)&7];
    private void SetSt(int n,double v) => _st[(_top+n)&7] = v;
    private void PushF(double v) { _top = (_top-1)&7; _st[_top] = v; }
    private double PopF() { double v = _st[_top]; _top = (_top+1)&7; return v; }
    private double ReadDouble(uint a) => BinaryPrimitives.ReadDoubleLittleEndian(At(a,8));
    private void Compare(double a,double b) { _fpStatus &= ~0x4500u; if (double.IsNaN(a) || double.IsNaN(b)) _fpStatus |= 0x4500; else if (a < b) _fpStatus |= 0x100; else if (a == b) _fpStatus |= 0x4000; }
    private static double Operate(int kind,double a,double b) => kind switch { 0 => a+b,1 => a*b,4 => a-b,5 => b-a,6 => a/b,_ => b/a };
    private double Rounded(double v) => (_fpControl >> 10&3) switch { 0 => Math.Round(v,MidpointRounding.ToEven),1 => Math.Floor(v),2 => Math.Ceiling(v),_ => Math.Truncate(v) };
    private static uint ToInt(double v) => v is >= -2147483648.0 and < 2147483648.0 ? (uint)(int)v : 0x80000000;

    private void Float(byte op)
    {
        ModRm(); int kind = _reg;
        if (_mod != 3)
        {
            switch (op)
            {
                case 0xd8: case 0xdc: case 0xda: case 0xde:
                {
                    double v = op switch { 0xd8 => ReadFloat(_ea),0xdc => ReadDouble(_ea),0xda => (int)Read32(_ea),_ => (short)Read16(_ea) };
                    if (kind is 2 or 3) { Compare(St(0),v); if (kind == 3) PopF(); } else SetSt(0,Operate(kind,St(0),v)); return;
                }
                case 0xd9:
                    switch (kind)
                    {
                        case 0: PushF(ReadFloat(_ea)); return;
                        case 2: WriteFloat(_ea,(float)St(0)); return; case 3: WriteFloat(_ea,(float)PopF()); return;
                        case 5: _fpControl = Read16(_ea); return; case 7: Write16(_ea,_fpControl); return;
                    }
                    break;
                case 0xdb: if (kind == 0) { PushF((int)Read32(_ea)); return; } if (kind == 2) { Write32(_ea,ToInt(Rounded(St(0)))); return; } if (kind == 3) { Write32(_ea,ToInt(Rounded(PopF()))); return; } break;
                case 0xdd: if (kind == 0) { PushF(ReadDouble(_ea)); return; } if (kind is 2 or 3) { BinaryPrimitives.WriteDoubleLittleEndian(At(_ea,8),St(0)); if (kind == 3) PopF(); return; } if (kind == 7) { Write16(_ea,_fpStatus); return; } break;
                case 0xdf: if (kind == 0) { PushF((short)Read16(_ea)); return; } if (kind == 5) { PushF(BinaryPrimitives.ReadInt64LittleEndian(At(_ea,8))); return; } if (kind == 7) { BinaryPrimitives.WriteInt64LittleEndian(At(_ea,8),(long)Rounded(PopF())); return; } break;
            }
        }
        else
        {
            int code = kind << 3|_rm;
            switch (op)
            {
                case 0xd8: if (kind is 2 or 3) { Compare(St(0),St(_rm)); if (kind == 3) PopF(); } else SetSt(0,Operate(kind,St(0),St(_rm))); return;
                case 0xdc: case 0xde:
                    if (op == 0xde && code == 0x19) { Compare(St(0),St(1)); PopF(); PopF(); return; }
                    if (kind is 2 or 3) break;
                    // The register forms store into ST(n): the "reversed" pair swaps against the memory forms.
                    SetSt(_rm,kind switch { 0 => St(_rm)+St(0),1 => St(_rm)*St(0),4 => St(0)-St(_rm),5 => St(_rm)-St(0),6 => St(0)/St(_rm),_ => St(_rm)/St(0) });
                    if (op == 0xde) PopF(); return;
                case 0xd9:
                    if (kind == 0) { PushF(St(_rm)); return; }
                    if (kind == 1) { double a = St(0); SetSt(0,St(_rm)); SetSt(_rm,a); return; }
                    switch (code)
                    {
                        case 0x20: SetSt(0,-St(0)); return; case 0x21: SetSt(0,Math.Abs(St(0))); return; case 0x24: Compare(St(0),0); return;
                        case 0x28: PushF(1); return; case 0x2b: PushF(Math.PI); return; case 0x2e: PushF(0); return;
                        case 0x3a: SetSt(0,Math.Sqrt(St(0))); return; case 0x3c: SetSt(0,Rounded(St(0))); return;
                        case 0x3e: SetSt(0,Math.Sin(St(0))); return; case 0x3f: SetSt(0,Math.Cos(St(0))); return;
                        case 0x33: { double x = PopF(); SetSt(0,Math.Atan2(St(0),x)); return; }
                    }
                    break;
                case 0xda: if (code == 0x29) { Compare(St(0),St(1)); PopF(); PopF(); return; } break;
                case 0xdb: if (code == 0x22) return; if (code == 0x23) { _top = 0; _fpStatus = 0; _fpControl = 0x37f; return; } break;
                case 0xdd: if (kind == 0) return; if (kind is 2 or 3) { SetSt(_rm,St(0)); if (kind == 3) PopF(); return; } if (kind is 4 or 5) { Compare(St(0),St(_rm)); if (kind == 5) PopF(); return; } break;
                case 0xdf: if (code == 0x20) { SetRegister(0,2,_fpStatus|(uint)_top << 11); return; } break;
            }
        }
        throw new NotSupportedException($"Mission script floating-point {op:x2}/{kind} at {_ip:x8}");
    }
}
