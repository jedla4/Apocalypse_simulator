using System.Drawing;
using System.Drawing.Drawing2D;
using zombie_hra.Entity;

namespace zombie_hra.map
{
    public static class MapExporter
    {
        public static void ExportMapWithPath(WorldMap map, NpcEntity npc, string outputPath, int pixelsPerTile = 20)
        {
            int mapTiles = 16 * 3;
            int imageSize = mapTiles * pixelsPerTile;
            int chunkSize = 3 * pixelsPerTile; // Velikost jednoho chunku v pixelech (např. 60px)

            using (Bitmap bmp = new Bitmap(imageSize, imageSize))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;

                // 1. Vykreslení barev dlaždic (jako původně)
                for (int chunkX = 0; chunkX < 16; chunkX++)
                {
                    for (int chunkY = 0; chunkY < 16; chunkY++)
                    {
                        MapChunk chunk = map.Chunks[chunkX, chunkY];
                        if (chunk == null) continue;

                        for (int tileX = 0; tileX < 3; tileX++)
                        {
                            for (int tileY = 0; tileY < 3; tileY++)
                            {
                                Color tileColor = GetColorForTile(chunk.Tiles[tileX, tileY].Type);
                                int px = ((chunkX * 3) + tileX) * pixelsPerTile;
                                int py = ((chunkY * 3) + tileY) * pixelsPerTile;

                                using (Brush brush = new SolidBrush(tileColor))
                                {
                                    g.FillRectangle(brush, px, py, pixelsPerTile, pixelsPerTile);
                                }
                            }
                        }
                    }
                }

                // 2. Vykreslení mřížky (jako původně)
                using (Pen chunkGridPen = new Pen(Color.Black, 2))
                {
                    for (int i = 0; i <= mapTiles; i += 3)
                    {
                        int linePos = i * pixelsPerTile;
                        g.DrawLine(chunkGridPen, linePos, 0, linePos, imageSize);
                        g.DrawLine(chunkGridPen, 0, linePos, imageSize, linePos);
                    }
                }

                // 3. VYKRESLENÍ TRASY NPC
                if (npc.FullPathHistory.Count > 0)
                {
                    // Nastavení červeného pera pro trasu
                    using (Pen pathPen = new Pen(Color.Red, 4))
                    {
                        pathPen.DashStyle = DashStyle.Dash; // Přerušovaná čára

                        for (int i = 0; i < npc.FullPathHistory.Count - 1; i++)
                        {
                            var current = npc.FullPathHistory[i];
                            var next = npc.FullPathHistory[i + 1];

                            // Výpočet středu chunku v pixelech
                            float currentPx = current.X * chunkSize + (chunkSize / 2f);
                            float currentPy = current.Y * chunkSize + (chunkSize / 2f);
                            float nextPx = next.X * chunkSize + (chunkSize / 2f);
                            float nextPy = next.Y * chunkSize + (chunkSize / 2f);

                            g.DrawLine(pathPen, currentPx, currentPy, nextPx, nextPy);
                        }
                    }

                    // Nakreslení tečky (kolečka) na aktuální pozici postavy
                    float currentPosX = npc.ChunkX * chunkSize + (chunkSize / 2f);
                    float currentPosY = npc.ChunkY * chunkSize + (chunkSize / 2f);

                    using (Brush markerBrush = new SolidBrush(Color.Red))
                    {
                        // Nakreslí kruh o průměru 14 pixelů uprostřed aktuálního chunku
                        g.FillEllipse(markerBrush, currentPosX - 7, currentPosY - 7, 14, 14);
                    }
                }

                bmp.Save(outputPath, System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"\n[Mapa] Cesta postavy {npc.Name} byla vyexportována do: {outputPath}");
            }
        }

        private static Color GetColorForTile(TileType type)
        {
            switch (type)
            {
                case TileType.Les: return Color.FromArgb(34, 139, 34);
                case TileType.Pole: return Color.FromArgb(154, 205, 50);
                case TileType.Vesnice: return Color.FromArgb(218, 165, 32);
                case TileType.Mesto: return Color.FromArgb(105, 105, 105);
                case TileType.Voda: return Color.FromArgb(30, 144, 255);
                case TileType.NahodnaBudova: return Color.FromArgb(220, 20, 60);
                default: return Color.Black;
            }
        }
    }
}
