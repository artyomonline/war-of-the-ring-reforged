using System.Text.Json.Nodes;
using Reforged.Formats;
using static Reforged.Install.MapGeometry;

namespace Reforged.Install;

/// <summary>A unit or building the map places, as a campaign mission starts with it.</summary>
public sealed record CampaignPiece(int Id,string Name,string Type,int Team,double X,double Z,double[] Angles,int Resource = -1,double Height = 0);
/// <summary>A camera set-up: where it stands and what it looks at, in source metres (height last).</summary>
public sealed record CampaignCamera(string Name,double[] Eye,double[] Target);
/// <summary>A camera flight: keys (time share, eye with its tangent, looked-at point) and the easing's keys (time, share of the way, tangents).</summary>
public sealed record CampaignFlight(string Name,double Seconds,(double At,double[] Eye,double[] Tangent,double[] Target)[] Keys,(double X,double Y,double DX,double DY)[] Ease)
{
    private static double Hermite(double a,double ta,double b,double tb,double t) => (2*t*t*t-3*t*t+1)*a+(t*t*t-2*t*t+t)*ta+(-2*t*t*t+3*t*t)*b+(t*t*t-t*t)*tb;
    public (double[] Eye,double[] Target) At(double share)
    {
        share = Math.Clamp(share,0,1);
        for (int i = 0; i+1 < Ease.Length; i++)
        {
            var (a,b) = (Ease[i],Ease[i+1]); if (share > b.X && i+2 < Ease.Length || b.X <= a.X) continue;
            double low = 0,high = 1; for (int n = 0; n < 24; n++) { double mid = (low+high)/2; if (Hermite(a.X,a.DX,b.X,b.DX,mid) < share) low = mid; else high = mid; }
            share = Math.Clamp(Hermite(a.Y,a.DY,b.Y,b.DY,(low+high)/2),0,1); break;
        }
        int k = 0; while (k+2 < Keys.Length && share > Keys[k+1].At) k++;
        if (Keys.Length == 1) return (Keys[0].Eye,Keys[0].Target);
        var (from,to) = (Keys[k],Keys[k+1]); double t = to.At > from.At ? Math.Clamp((share-from.At)/(to.At-from.At),0,1) : 1;
        var eye = new double[3]; for (int i = 0; i < 3; i++) eye[i] = Hermite(from.Eye[i],from.Tangent[i],to.Eye[i],to.Tangent[i],t);
        // The gaze turns from one key's direction to the next's.
        double smooth = t*t*(3-2*t); if (Keys.Length == 2) smooth = t;
        double[] Look(double[] e,double[] g) { double x = g[0]-e[0],y = g[1]-e[1],z = g[2]-e[2],l = Math.Max(.001,Math.Sqrt(x*x+y*y+z*z)); return [x/l,y/l,z/l,l]; }
        var (p,q) = (Look(from.Eye,from.Target),Look(to.Eye,to.Target)); double angle = Math.Acos(Math.Clamp(p[0]*q[0]+p[1]*q[1]+p[2]*q[2],-1,1));
        double u = angle < .001 ? 1-smooth : Math.Sin((1-smooth)*angle)/Math.Sin(angle),v = angle < .001 ? smooth : Math.Sin(smooth*angle)/Math.Sin(angle),reach = 10;
        return (eye,[eye[0]+(p[0]*u+q[0]*v)*reach,eye[1]+(p[1]*u+q[1]*v)*reach,eye[2]+(p[2]*u+q[2]*v)*reach]);
    }
}

public sealed record CampaignMission(int Id,string Stem,string Script,string TitleSymbol,string DescriptionSymbol,string EpilogueSymbol,int Prologue,int Epilogue,bool Good)
{
    /// <summary>The missions to win before this one opens.</summary>
    public int[] Required { get; init; } = [];
}

/// <summary>Everything of a campaign map that is not a skirmish's: the pieces standing on it, its script's waypoints and cameras.</summary>
public sealed class CampaignContent
{
    public required List<CampaignPiece> Units { get; init; }
    public required List<CampaignPiece> Buildings { get; init; }
    public required List<CampaignPiece> Boulders { get; init; }
    public required Dictionary<string,int> Objects { get; init; }
    /// <summary>Where the map's named objects stand, and those that can be broken with their strength.</summary>
    public required Dictionary<int,(double X,double Z)> ObjectPlaces { get; init; }
    /// <summary>The model of each of the map's named objects, for those a script moves (a gate).</summary>
    /// <summary>Each player's row of TeamColors, as the map gives it: most missions' foes are all red.</summary>
    public Dictionary<int,int> Colours { get; init; } = [];
    /// <summary>Sides at one from the start, by the map: a player's record says of each other player ally (0), foe (1) or nothing (2). A pair is
    /// allied when either says so and neither says foe.</summary>
    public List<(int,int)> Allies { get; init; } = [];
    /// <summary>Players the map keeps at peace with each other: neither helps, neither strikes.</summary>
    public List<(int,int)> Neutrals { get; init; } = [];
    public Dictionary<int,string> ObjectModels { get; init; } = [];
    /// <summary>What the original says of each object, should a script give it eyes or have it broken.</summary>
    public Dictionary<int,Reforged.Simulation.ObjectTraits> ObjectTraits { get; init; } = [];
    public required List<(CampaignPiece Piece,int Health,int Sound,int Effect,int Stays)> Breakables { get; init; }
    public required List<PackMap.Marker> Waypoints { get; init; }
    public List<string> Census { get; init; } = [];
    public List<(string Name,float[] Limits)> Boundaries { get; init; } = [];
    public required List<CampaignCamera> Cameras { get; init; }
    public List<CampaignFlight> Flights { get; init; } = [];
    /// <summary>The walls the script puts up and takes down, by number: runs of cells (from, to, row) of the walkers' grid.</summary>
    public required SortedDictionary<int,List<(int From,int To,int Row)>> Roadblocks { get; init; }
    public required double Spacing { get; init; }
    /// <summary>Each player's side: good or evil.</summary>
    public required SortedDictionary<int,string> Sides { get; init; }
}

public sealed partial class PackMap
{
    /// <summary>Obstacle ids of a mission's standing buildings: above the map's own objects'.</summary>
    public const int CampaignBuildingBase = 50000;
    public const int RoadblockBase = 48000;

    /// <summary>The good side's three lessons, over one map.</summary>
    public static readonly string[] LightTutorials = ["Light_Side_Tutorial_1","Light_Side_Tutorial_2","Light_Side_Tutorial_3"];
    /// <summary>The missions this build can play, by script file.</summary>
    public static readonly string[] CampaignStems = ["LS01_Grey_Ledge","LS02_Siege_of_the_Iron_Hills","LS03_Dol_Guldur","LS04_Dol_Guldur","LS05_Dol_Guldur","LS06_Minas_Morgul",
        "LS07_Bridge_of_Osgiliath","LS08_Lothlorien","LS09_Purge_Of_Edoras","Helms_Deep","LS10_Balrog",
        "DS01_Mouths_of_Entwash","DS02_Beacons_of_Gondor","DS03_Clearing_the_Way","DS04_Darkness_Returns","DS05_Sweep_of_the_Trollshaws","DS06_Birth_of_the_UrukHai",
        "DS07_Cirith_Ungol","DS08_Morgul_Road","DS09_A_Hidden_Plan","DS10_Minas_Ithil",DarkTutorial,.. LightTutorials];
    /// <summary>The dark side's lesson: its row in Missions names neither map nor script.</summary>
    public const string DarkTutorial = "Dark_Side_Tutorial";
    /// <summary>The dark campaign's maps: there still scenery closes only the ground the map paints shut, as in the original, whose walkers know
    /// nothing else: the arch of the old wall before Rohan, the trees at the barrows, the gate of Minas Ithil.</summary>
    public static bool DarkMission(string stem) => stem.StartsWith("DS",StringComparison.OrdinalIgnoreCase) || stem == DarkTutorial;
    /// <summary>Missions with a way only the smallest bodies fit: the two cells out of the barrows of the Druadan forest, which wights must walk.</summary>
    public static readonly string[] TightMissions = ["DS06_Birth_of_the_UrukHai"];
    /// <summary>A mission's level: three of them are fought over the same Dol Guldur, so a mission goes by its script's name.</summary>
    public static string CampaignLevel(string stem) => stem switch { "LS04_Dol_Guldur" or "LS05_Dol_Guldur" => "LS03_Dol_Guldur", "Helms_Deep" => "Helms Deep", DarkTutorial => "DS00_Tutorial", "Light_Side_Tutorial_1" or "Light_Side_Tutorial_2" or "Light_Side_Tutorial_3" => "LS00_Tutorial", "LS09_Purge_of_Edoras" => "LS09_Purge_Of_Edoras", _ => stem };
    public static bool IsCampaign(string stem) => CampaignStems.Contains(stem,StringComparer.OrdinalIgnoreCase);

    public CampaignMission? Mission(string stem)
    {
        var record = db["Missions"].Records.FirstOrDefault(r => Path.GetFileNameWithoutExtension(r.Text("ScriptFileName")).Equals(stem,StringComparison.OrdinalIgnoreCase));
        string[] lessons = [.. LightTutorials,DarkTutorial]; int which = Array.FindIndex(lessons,l => l.Equals(stem,StringComparison.OrdinalIgnoreCase)); string row = which < 0 ? "" : "MISSION_TUTORIAL_"+new[] { "ONE","TWO","THREE","FOUR" }[which];
        if (record == null && which >= 0 && db["Missions"].Records.FirstOrDefault(r => r.Name == row) is { } lesson)
            return Mission(lesson) with { Stem = lessons[which],Script = lessons[which]+".dll",EpilogueSymbol = "",Prologue = -1,Epilogue = -1,Good = which < 3 };
        return record == null ? null : Mission(record);
    }

    /// <summary>The good side's missions in the order they are played.</summary>
    public CampaignMission[] GoodMissions() => [.. db["Missions"].Records.Where(r => r.Int("ClanType") == 1 && r.Text("MapFileName").Length > 0).OrderBy(r => r.Text("ScriptFileName").StartsWith("LS",StringComparison.OrdinalIgnoreCase) ? r.Text("ScriptFileName") : "LS99",StringComparer.OrdinalIgnoreCase).Select(Mission)];

    /// <summary>The evil side's missions in the order they are played, which their scripts' numbers give.</summary>
    public CampaignMission[] EvilMissions() => [.. db["Missions"].Records.Where(r => r.Int("ClanType") == 2 && r.Text("MapFileName").Length > 0).OrderBy(r => r.Text("ScriptFileName"),StringComparer.OrdinalIgnoreCase).Select(Mission)];

    private CampaignMission Mission(LqrRecord record)
    {
        string stem = Path.GetFileNameWithoutExtension(record.Text("ScriptFileName"));
        string Symbol(string column) => db["InterfaceTextIDs"].Get(record.Int(column))?.Name.Replace("INTERFACE_TEXT_ID_","") ?? "";
        return new(record.Id,stem,record.Text("ScriptFileName"),Symbol("InterfaceTextIDName"),Symbol("InterfaceTextIDDescription"),Symbol("InterfaceTextIDEpilogue"),
            record.Int("DialoguePrologue"),record.Int("DialogueEpilogue"),record.Int("ClanType") == 1) { Required = [.. new[] { "RequiredMission1","RequiredMission2","RequiredMission3" }.Select(record.Int).Where(id => id >= 0)] };
    }

    /// <summary>A campaign map as the match loader takes it: the skirmish layout without start bases, its units as the spawns and
    /// its buildings and boulders taken out of the fixed scenery.</summary>
    private MapBuild CampaignLayout(string stem,string content)
    {
        var world = Read(stem); var resolver = Resolver;
        var walker = world.Categories.First(c => c.Name == "PATHING_CATEGORY_WALKER");
        int width = (int)walker.Grid![0],height = (int)walker.Grid[1]; double spacing = world.CellSize;
        var resources = ResourceNodes(world);
        var units = new List<CampaignPiece>(); var buildings = new List<CampaignPiece>(); var boulders = new List<CampaignPiece>(); var objects = new Dictionary<string,int>(); var places = new Dictionary<int,(double,double)>(); var breakables = new List<(CampaignPiece,int,int,int,int)>();
        var heights = new Dictionary<int,double>(); var taken = new HashSet<WorldObject>(); var shapes = new Dictionary<int,string>();
        var census = new List<string>(); var sights = new Dictionary<int,Reforged.Simulation.ObjectTraits>();
        foreach (var obj in world.Placements.Objects)
        {
            // What the map holds, for the checks against the original: the kind, whether this build takes it for one of its own, and what a player could do with it.
            census.Add(obj.DatabaseTable != "Objects" ? $"{obj.DatabaseTable} {obj.DatabaseName} team {obj.Owner}{(obj.DatabaseTable == "Buildings" && !SkirmishCatalog.IsSkirmishBuilding(obj.DatabaseName) ? " UNKNOWN" : "")}"
                : $"Objects {obj.DatabaseName} "+string.Join(' ',new[] { "IsSelectable","IgnoresMouseClicks","HasHealth","MaxHealth","IsAttackable","IsForceTargetable","CanBeUserActivated","IsPushable","IsDetector","SightRange","BattleGear1","DefaultPlaceOfPower1","CreatesCorruption","RevealsFOW","DestructionEffectType","DestructionSoundType","PersistsAfterDeath","InitialResources","IsWalkable" }
                    .Select(c => (c,v: db["Objects"].Get((int)obj.Reference)![c])).Where(p => p.v is int and not (0 or -1) || p.v is float and not 0f || p.v is bool and true).Select(p => $"{p.c}={p.v}")));
            var piece = new CampaignPiece((int)obj.ObjectId,obj.Name,obj.DatabaseName!,(int)obj.Owner,obj.Position[0],obj.Position[1],obj.Angles,Height: obj.Position[2]);
            if (obj.DatabaseTable == "Units") { heights[piece.Id] = obj.Position[2]; units.Add(piece); taken.Add(obj); }
            else if (obj.DatabaseTable == "Buildings" && SkirmishCatalog.IsSkirmishBuilding(obj.DatabaseName))
            {
                bool gathers = obj.DatabaseName!.EndsWith("_FOOD_STRUCTURE",StringComparison.Ordinal) || obj.DatabaseName.EndsWith("_BLACKSMITH",StringComparison.Ordinal);
                var under = gathers ? resources.Where(r => PyMath.Hypot(r.Position[0]-piece.X,r.Position[1]-piece.Z) < 6).OrderBy(r => PyMath.Hypot(r.Position[0]-piece.X,r.Position[1]-piece.Z)).FirstOrDefault() : null;
                buildings.Add(piece with { Resource = (int)(under?.Id ?? -1) }); taken.Add(obj);
            }
            else if (obj.DatabaseTable == "Objects")
            {
                objects.TryAdd(obj.Name,(int)obj.ObjectId); if (obj.Model is { } shape) shapes[(int)obj.ObjectId] = shape; places[(int)obj.ObjectId] = (piece.X,piece.Z); { var own = db["Objects"].Get((int)obj.Reference)!; sights[(int)obj.ObjectId] = new((int)(own.Float("SightRange")*1000),Math.Max(1,own.Int("MaxHealth")),own.Int("DestructionSoundType"),own.Int("DestructionEffectType"),own.Int("PersistsAfterDeath") != 0); }
                var kind = db["Objects"].Get((int)obj.Reference)!; if (kind.Int("IsAttackable") != 0 && kind.Int("HasHealth") != 0) breakables.Add((piece,Math.Max(1,kind.Int("MaxHealth")),kind.Int("DestructionSoundType"),kind.Int("DestructionEffectType"),kind.Int("PersistsAfterDeath")));
                if (db["Objects"].Get((int)obj.Reference)!.Int("IsPushable") != 0) boulders.Add(piece);
            }
        }
        // The buildings' own footprints as the map turns them, then the buildings leave the scenery.
        var standing = MapNavigation.PlacedFootprints(world,resolver).Where(f => buildings.Any(b => b.Id == f.ObjectId && b.Resource < 0))
            .Select(f => f with { ObjectId = f.ObjectId+CampaignBuildingBase,Name = "Campaign building "+f.ObjectId }).ToList();
        world.Placements.Objects = [.. world.Placements.Objects.Where(o => !taken.Contains(o))];
        var sites = new JsonArray(); var siteFootprints = new List<Footprint>();
        foreach (var node in resources)
        {
            long obstacle = SiteObstacleBase+node.Id;
            siteFootprints.Add(BuildingFootprint(resolver,SiteBuildings[node.Kind],node.Position[0],node.Position[1],node.Position[2],obstacle) with { Name = $"Resource construction {node.Id}" });
            sites.Add(new JsonObject { ["resource"] = node.Id, ["kind"] = node.Kind, ["obstacle"] = obstacle });
        }
        // What a mission's rules know by its footprint keeps it: the ore, the wells, the places of power.
        var fixtures = resources.Select(r => (int)r.Id).Concat(world.Placements.Objects.Where(o => o.DatabaseTable == "Objects" && db["Objects"].Get((int)o.Reference) is { } kind && kind.Int("IsSelectable") != 0 && kind.Int("IgnoresMouseClicks") == 0).Select(o => (int)o.ObjectId)).ToHashSet();
        var navigation = MapNavigation.Build(world,resolver,[.. standing,.. siteFootprints],[.. siteFootprints.Select(f => f.ObjectId)],precise: true,audit: false,trustPainted: true,
            through: DarkMission(stem) ? o => o.DatabaseTable == "Objects" && !fixtures.Contains((int)o.ObjectId) && db["Objects"].Get((int)o.Reference) is { } kind && !(kind.Int("IsAttackable") != 0 && kind.Int("HasHealth") != 0) && kind.Int("IsPushable") == 0 : null);
        int Cell(double x,double z) => Math.Clamp((int)(z/spacing),0,height-1)*width+Math.Clamp((int)(x/spacing),0,width-1);
        var spawns = new JsonArray([.. units.Select(u => (JsonNode)new JsonObject { ["team"] = u.Team, ["cell"] = Cell(u.X,u.Z), ["height"] = (int)Math.Round(heights.GetValueOrDefault(u.Id)*1000), ["group"] = u.Team, ["unit"] = u.Type, ["object"] = u.Id })]);
        var nodes = new JsonArray([.. resources.Select(node => (JsonNode)new JsonObject { ["id"] = node.Id, ["name"] = node.Name, ["kind"] = node.Kind, ["model"] = node.Model,
            ["position"] = Doubles(node.Position), ["angles_degrees"] = Doubles(node.Angles), ["initial"] = node.Initial, ["start_team"] = null })]);
        var first = units.FirstOrDefault(u => u.Team == 0);
        var manifest = new JsonObject
        {
            ["format_version"] = 1, ["mode"] = "skirmish", ["campaign"] = true, ["name"] = Title(stem), ["map"] = "map/scene.glb", ["map_file"] = CampaignLevel(stem)+".wor",
            ["players"] = 1, ["content"] = content, ["spawns"] = spawns, ["groups"] = new JsonArray(), ["camera_cell"] = first == null ? Cell(width*spacing/2,height*spacing/2) : Cell(first.X,first.Z),
            ["lighting"] = Lighting(world),
            ["skirmish"] = new JsonObject { ["resources"] = nodes, ["construction"] = new JsonObject { ["sites"] = sites }, ["selectable_objects"] = SelectableObjects(world), ["bases"] = new JsonArray() },
            ["source_sha256"] = world.Sha256,
        };
        // Player records: the number, then the side (1 Good, 2 Evil, 0 nobody's).
        var sides = new SortedDictionary<int,string>();
        foreach (var player in world.Placements.Players) if (player[5] is 1 or 2) sides[(int)player[4]] = player[5] == 1 ? "good" : "evil";
        var colours = world.Placements.Players.Where(p => p.Length > 6 && p[6] < 16).GroupBy(p => (int)p[4]).ToDictionary(g => g.Key,g => (int)g.First()[6]);
        var players = world.Placements.Players.Where(p => p.Length > 17 && p[5] is 1 or 2).GroupBy(p => (int)p[4]).ToDictionary(g => g.Key,g => g.First());
        var allies = new List<(int,int)>();
        foreach (int one in players.Keys.Order()) foreach (int other in players.Keys.Order()) if (one < other && other < 10 && (players[one][8+other],players[other][8+one]) is (0,not 1) or (not 1,0)) allies.Add((one,other));
        // 0 is an ally, 1 an enemy, 2 a neutral.
        var neutrals = (from one in players.Keys.Order() from other in players.Keys.Order() where one < other && other < 10 && players[one][8+other] == 2 && players[other][8+one] == 2 select (one,other)).ToList();
        var cameras = world.Tail.CameraWaypoints.Select(c => new CampaignCamera(world.Names[c[0]],[F(c[4]),F(c[5]),F(c[6])],[F(c[8]),F(c[9]),F(c[10])])).ToList();
        var flights = world.Tail.Flights.Where(f => f.Keys.Length > 0 && f.Eye.Length == f.Keys.Length).Select(f =>
        {
            double whole = F(f.Eye[^1][1]); bool even = f.Even && whole > .1;
            return new CampaignFlight(world.Names[f.Name],f.Milliseconds/1000.0,[.. f.Keys.Select((k,i) =>
            {
                return (even ? F(f.Eye[i][1])/whole : i/(double)Math.Max(1,f.Keys.Length-1),new double[] { F(k[1]),F(k[2]),F(k[3]) },new double[] { F(f.Eye[i][6]),F(f.Eye[i][7]),F(f.Eye[i][8]) },new double[] { F(k[5]),F(k[6]),F(k[7]) });
            })],[.. f.Ease.Select(e => ((double)F(e[2]),(double)F(e[3]),(double)F(e[6]),(double)F(e[7])))]);
        }).ToList();
        var roadblocks = new SortedDictionary<int,List<(int,int,int)>>();
        if (walker.Graph is { } graph)
        {
            var cells = graph.RegionCells();
            int Wall(int i) => cells[i] < 0 || graph.Regions[cells[i]].RawWords[6] is var number && number == uint.MaxValue ? -1 : (int)graph.Regions[cells[i]].RawWords[6];
            for (int z = 0; z < height; z++)
                for (int x = 0; x < width; x++)
                {
                    int wall = Wall(z*width+x),from = x; if (wall < 0) continue;
                    while (x+1 < width && Wall(z*width+x+1) == wall) x++;
                    if (!roadblocks.TryGetValue(wall,out var runs)) roadblocks[wall] = runs = []; runs.Add((from,x,z));
                }
        }
        return new(stem,world,manifest,navigation) { Campaign = new() { Census = census,ObjectTraits = sights,ObjectPlaces = places,ObjectModels = shapes,Breakables = breakables,Roadblocks = roadblocks,Spacing = spacing, Units = units,Buildings = buildings,Boulders = boulders,Objects = objects,
            Waypoints = [.. Markers(world).Where(m => m.Kind == 4)],Boundaries = [.. world.Tail.Boundaries.Select(b => (b.Name < world.Names.Length ? world.Names[(int)b.Name] : "",b.Limits))],Cameras = cameras,Flights = flights,Sides = sides,Colours = colours,Allies = allies,Neutrals = neutrals } };
    }
}
