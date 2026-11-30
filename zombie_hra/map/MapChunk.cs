using zombie_hra.Entity;
using zombie_hra.items;

namespace zombie_hra.map
{
    public enum ChunkType
    {
        City,
        Town,
        Village,
        Forest,
        Water // Přidáno pro modrá políčka z obrázkové mapy
    }
    public class MapChunk
    {
        public ChunkType Type { get; private set; }
        public MapTile[,] Tiles { get; private set; } = new MapTile[3, 3];
        public Camp? Camp { get; set; } = null;
        public bool HasCamp => Camp != null;

        public MapChunk(ChunkType type, Random rnd)
        {
            Type = type;
            GenerateInternalTiles(rnd);
        }



        /// <summary>
        /// Pasivní efekty postavených budov na tomto chunku (volat jednou za tah).
        /// </summary>
        
        private void GenerateInternalTiles(Random rnd)
        {
            switch (Type)
            {
                case ChunkType.City:
                    // City: všech 9 dlaždic je město
                    FillAll(TileType.Mesto);
                    break;

                case ChunkType.Town:
                    // Town: prostřední je město, okolí vesnice
                    FillAll(TileType.Vesnice);
                    Tiles[1, 1] = new MapTile(TileType.Mesto);
                    break;

                case ChunkType.Village:
                    // Village: 1x vesnice, 1x náhodná budova, 7x pole
                    FillAll(TileType.Pole);
                    PlaceRandomTiles(rnd, new[] { TileType.Vesnice, TileType.NahodnaBudova });
                    break;

                case ChunkType.Forest:
                    // Forest: 8x les, 1x náhodná budova
                    FillAll(TileType.Les);
                    PlaceRandomTiles(rnd, new[] { TileType.NahodnaBudova });
                    break;

                case ChunkType.Water:
                    // Výchozí chování pro vodní plochy
                    FillAll(TileType.Voda);
                    break;
            }
        }

        private void FillAll(TileType defaultType)
        {
            for (int x = 0; x < 3; x++)
            {
                for (int y = 0; y < 3; y++)
                {
                    Tiles[x, y] = new MapTile(defaultType);
                }
            }
        }

        private void PlaceRandomTiles(Random rnd, TileType[] typesToPlace)
        {
            // Vytvoříme seznam všech 9 dostupných pozic (0 až 8)
            List<int> availablePositions = Enumerable.Range(0, 9).ToList();

            foreach (var type in typesToPlace)
            {
                // Vybereme náhodný index z dostupných
                int index = rnd.Next(availablePositions.Count);
                int pos = availablePositions[index];
                availablePositions.RemoveAt(index);

                // Převod 1D pozice (0-8) na 2D souřadnice (3x3)
                int x = pos % 3;
                int y = pos / 3;
                Tiles[x, y].Type = type;
            }
        }
    }
}
