using Godot;

namespace Reforged.Rendering;

/// <summary>Mac fork: the original's blood lies on the ground in pictures of 64 by 64 dots, a blur on today's screens. The same picture, four times as fine: its colours are
/// drawn smoothly between the dots and its edge, where it was half see-through, becomes a line. Shape and colour stay.</summary>
public static class CrispPicture
{
    private const int Finer = 4;
    public static Image Make(Image source)
    {
        int width = source.GetWidth(),height = source.GetHeight(); if (Math.Max(width,height) > 128) return source;
        using var plain = (Image)source.Duplicate(); if (plain.IsCompressed()) plain.Decompress(); plain.Convert(Image.Format.Rgba8); byte[] from = plain.GetData(); int w = width*Finer,h = height*Finer; var to = new byte[w*h*4];
        float Weight(float t) { t = Math.Abs(t); return t < 1 ? 1.5f*t*t*t-2.5f*t*t+1 : t < 2 ? -.5f*t*t*t+2.5f*t*t-4*t+2 : 0; }
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float sx = (x+.5f)/Finer-.5f,sy = (y+.5f)/Finer-.5f; int bx = (int)MathF.Floor(sx),by = (int)MathF.Floor(sy); float r = 0,g = 0,b = 0,a = 0;
            for (int j = -1; j <= 2; j++) for (int i = -1; i <= 2; i++)
            {
                int at = (Math.Clamp(by+j,0,height-1)*width+Math.Clamp(bx+i,0,width-1))*4; float share = Weight(sx-bx-i)*Weight(sy-by-j),alpha = from[at+3]/255f*share; r += from[at]*alpha; g += from[at+1]*alpha; b += from[at+2]*alpha; a += alpha;
            }
            int put = (y*w+x)*4; if (a < .004f) continue; float edge = Math.Clamp((a-.3f)/.4f,0,1); edge = edge*edge*(3-2*edge);
            to[put] = (byte)Math.Clamp(r/a,0,255); to[put+1] = (byte)Math.Clamp(g/a,0,255); to[put+2] = (byte)Math.Clamp(b/a,0,255); to[put+3] = (byte)(edge*255);
        }
        return Image.CreateFromData(w,h,false,Image.Format.Rgba8,to);
    }
}
