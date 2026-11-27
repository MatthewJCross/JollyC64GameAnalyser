using JollyC64GameAnalyser.Models.Games;
namespace JollyC64GameAnalyser.Core.Graphics;
public static class RoomGraphics
{
    public static PixelImage Render(GameRoom room, int size, int[] colours, byte[]? patterns = null, bool atlas = false)
    {
        if(size is not (8 or 32) || colours.Length != 4 || colours.Any(c => c < 0 || c > 15) || (patterns != null && patterns.Length != 32)) throw new ArgumentException("Invalid room graphics settings.");
        int width = (atlas ? 4 : 32)*size, height = (atlas ? 1 : 16)*size;
        byte[] pixels = new byte[width*height*4];
        for(int y=0;y<height;y++) for(int x=0;x<width;x++)
        {
            int tile = atlas ? x/size : room.Tiles[y/size][x/size];
            int colour = colours[tile];
            if(patterns != null && (patterns[tile*8+(y%size)*8/size] & (128 >> ((x%size)*8/size))) == 0) colour=colours[0];
            uint rgb=VicGraphics.Palette[colour];
             int p=(y*width+x)*4;
            pixels[p]=(byte)rgb;
             pixels[p+1]=(byte)(rgb>>8);
             pixels[p+2]=(byte)(rgb>>16);
             pixels[p+3]=255;
        }
        return new(width,height,pixels);
    }
}
