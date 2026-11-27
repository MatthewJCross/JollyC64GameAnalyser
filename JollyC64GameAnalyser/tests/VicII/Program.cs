using PROJECTNAME.Game;

for (int scroll = 0; scroll < 8; scroll++)
{
    var vic = new VicII();
    vic.Reset();
    for (int raster = 48; raster < 248; raster++)
    {
        vic.Counter = vic.Base;
        if ((raster & 7) == scroll)
            vic.BeginBadline();
        if (raster >= 48 + scroll)
        {
            int offset = raster - 48 - scroll;
            if (!vic.Active || vic.Row != offset % 8 || vic.Counter != (offset / 8 * 40 & 1023))
                throw new Exception($"Scroll {scroll}, raster {raster}: incorrect row or video counter");
        }
        else if (vic.Active)
            throw new Exception("Display active before first badline");
        vic.EndLine();
    }
}
Console.WriteLine("Eight fine-scroll row sequencing cases passed.");
