using System;
using System.Collections.Generic;
using System.Text;

namespace zombie_hra.map
{



    public class WorldMap
    {
        public const int MAP_SIZE = 16;
        public MapChunk[,] Chunks { get; private set; } = new MapChunk[MAP_SIZE, MAP_SIZE];

        // Vizuální přepis 16x16 gridu z obrázku
        private readonly string[] _rawMap = new string[]
        {/*
            "VVVV",
            "VVVV",
            "VVVV",
            "VVVV"
            */
            
        "VTVVWTVVVVFVWWFV", // Řádek 0
        "VVVVFFVTVVVCVFFV", // Řádek 1
        "FCVTVVVVVVTVVVVF", // Řádek 2
        "FFVFVVTVFVVVVTVV", // Řádek 3
        "TVFFVCVVFVVFVFFF", // Řádek 4
        "VVTFVVVVVVTFVFFV", // Řádek 5
        "VCVVVVTVCVFFVVTV", // Řádek 6
        "VVVVVTVVVFFFVVFV", // Řádek 7
        "WWTVVVFFFWWWVCFV", // Řádek 8
        "FFFVVTFFFWVWVVFV", // Řádek 9
        "FFFVVVVVFWWWVTFV", // Řádek 10
        "FFFFCVTVVFFFVVVV", // Řádek 11
        "VTVFVVVVVVVVVVTV", // Řádek 12
        "FFVVVVVVFFTVCVVW", // Řádek 13
        "FFVTVFTVVFFVVFFF", // Řádek 14
        "VVVVFFFVVFVVVFTF"  // Řádek 15
            
        };

        public WorldMap(int seed)
        {
            // Seed zajistí, že náhodné budovy uvnitř chunků (les/vesnice) 
            // budou při každém spuštění hry na stejném místě.
            Random rnd = new Random(seed);

            for (int y = 0; y < MAP_SIZE; y++)
            {
                for (int x = 0; x < MAP_SIZE; x++)
                {
                    char tileChar = _rawMap[y][x];
                    ChunkType type = ParseChunkType(tileChar);
                    Chunks[x, y] = new MapChunk(type, rnd);
                }
            }
        }

        private ChunkType ParseChunkType(char c)
        {
            return c switch
            {
                'C' => ChunkType.City,
                'T' => ChunkType.Town,
                'V' => ChunkType.Village,
                'F' => ChunkType.Forest,
                'W' => ChunkType.Water,
                _ => ChunkType.Village // Fallback
            };
        }

        // Získání konkrétní 1x1 dlaždice z celé mapy (pro pathfinding)
        public MapTile GetTileAtGlobal(int globalX, int globalY)
        {
            if (globalX < 0 || globalY < 0) return null;
            int chunkX = globalX / 3;
            int chunkY = globalY / 3;
            int tileX = globalX % 3;
            int tileY = globalY % 3;

            if (chunkX < 0 || chunkX >= MAP_SIZE || chunkY < 0 || chunkY >= MAP_SIZE)
                return null;

            return Chunks[chunkX, chunkY].Tiles[tileX, tileY];
        }
        /// <summary>
        /// Bezpečné získání chunku s kontrolou hranic mapy (řeší volání map.GetChunk z Party.cs).
        /// </summary>
        public MapChunk? GetChunk(int x, int y)
        {
            if (x < 0 || x >= MAP_SIZE || y < 0 || y >= MAP_SIZE)
                return null;

            return Chunks[x, y];
        }

        /// <summary>
        /// Zjistí, jestli daný chunk sousedí s určitým biomem (klíčové pro vodní elektrárnu vedle Water).
        /// </summary>
        public bool IsAdjacentTo(int x, int y, ChunkType type)
        {
            int[] dx = { -1, 1, 0, 0 };
            int[] dy = { 0, 0, -1, 1 };

            for (int i = 0; i < 4; i++)
            {
                var neighbor = GetChunk(x + dx[i], y + dy[i]);
                if (neighbor != null && neighbor.Type == type)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Najde nejbližší chunk daného typu (např. nejbližší Forest pro dřevo nebo City/Town pro sklo).
        /// </summary>
        public (int x, int y)? FindNearestChunk(int fromX, int fromY, params ChunkType[] targetTypes)
        {
            (int x, int y)? best = null;
            int bestDist = int.MaxValue;

            for (int x = 0; x < MAP_SIZE; x++)
            {
                for (int y = 0; y < MAP_SIZE; y++)
                {
                    if (Array.IndexOf(targetTypes, Chunks[x, y].Type) >= 0)
                    {
                        int dist = Math.Abs(x - fromX) + Math.Abs(y - fromY);
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            best = (x, y);
                        }
                    }
                }
            }

            return best;
        }
    }
}
