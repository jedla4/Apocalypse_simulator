namespace zombie_hra.map
{
    public enum TileType
    {
        Les,
        Pole,
        Vesnice,
        Mesto,
        Voda,
        NahodnaBudova
    }

    public class MapTile
    {
        public TileType Type { get; set; }

        // Zde později přibudou komponenty probírané dříve:
        // public int DefenseLevel { get; set; }
        // public int OwnerId { get; set; }

        public MapTile(TileType type)
        {
            Type = type;
        }
    }
}
