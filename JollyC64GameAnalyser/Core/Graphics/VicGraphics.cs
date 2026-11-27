namespace JollyC64GameAnalyser.Core.Graphics;

public enum GraphicsMode { Characters, MulticolourCharacters, Sprites, MulticolourSprites, Bitmap, MulticolourBitmap }
public sealed record PixelImage(int Width, int Height, byte[] Bgra);
public static class VicGraphics
{
    // Representative PAL palette; analogue output varies by machine/display.
    public static readonly uint[] Palette = [0x000000,0xFFFFFF,0x813338,0x75CEC8,0x8E3C97,0x56AC4D,0x2E2C9B,0xEDF171,0x8E5029,0x553800,0xC46C71,0x4A4A4A,0x7B7B7B,0xA9FF9F,0x706DEB,0xB2B2B2];
    public static PixelImage Render(byte[] ram, GraphicsMode mode, int address, int screen, int colour, int bg, int fg, int mc1, int mc2, bool transparent)
    {
        if(ram.Length!=65536) throw new ArgumentException("Expected 64 KB RAM.");
        bool sprite=mode is GraphicsMode.Sprites or GraphicsMode.MulticolourSprites;
        bool bitmap=mode is GraphicsMode.Bitmap or GraphicsMode.MulticolourBitmap;
        bool multi=mode is GraphicsMode.MulticolourSprites or GraphicsMode.MulticolourCharacters or GraphicsMode.MulticolourBitmap;
        int count=sprite?64:256, w=bitmap?320:sprite?24:8, h=bitmap?200:sprite?21:8;
        int columns=sprite?8:16, pitch=sprite?64:8;
        Check(address,bitmap?8000:count*pitch);
        if(bitmap) {Check(screen,1000);
            if(multi)Check(colour,1000);}
        int width=bitmap?w:w*columns,height=bitmap?h:h*(count/columns);
        byte[] pixels=new byte[width*height*4];
        void Put(int x,int y,int c,bool clear=false){uint rgb=Palette[c&15];
            int p=(y*width+x)*4;
            pixels[p]=(byte)rgb;
            pixels[p+1]=(byte)(rgb>>8);
            pixels[p+2]=(byte)(rgb>>16);
            pixels[p+3]=(byte)(clear?0:255);}
        if(bitmap){for(int cy=0;cy<25;cy++)for(int cx=0;cx<40;cx++){int cell=cy*40+cx;
                int s=ram[screen+cell];
                for(int y=0;y<8;y++){int b=ram[address+cell*8+y];
                    for(int x=0;x<8;x++){int v=multi?(b>>(6-2*(x/2)))&3:(b>>(7-x))&1;
                        int c=multi?v switch{0=>bg,1=>s>>4,2=>s&15,_=>ram[colour+cell]&15}:v==0?s&15:s>>4;
                        Put(cx*8+x,cy*8+y,c);}}}}
        else {for(int i=0;i<count;i++)for(int y=0;y<h;y++)for(int x=0;x<w;x++){int b=ram[address+i*pitch+y*(w/8)+x/8];
                int v=multi?(b>>(6-2*((x%8)/2)))&3:(b>>(7-x%8))&1;
                int c=multi?(sprite?v switch{0=>bg,1=>mc1,2=>fg,_=>mc2}:v switch{0=>bg,1=>mc1,2=>mc2,_=>fg&7}):v==0?bg:fg;
                Put(i%columns*w+x,i/columns*h+y,c,sprite&&transparent&&v==0);}}
        return new(width,height,pixels);
    }
    static void Check(int start,int length){if(start<0||start>65536-length)throw new ArgumentOutOfRangeException(nameof(start),"Graphics range exceeds 64 KB RAM.");}
}
