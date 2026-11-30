namespace zombie_hra
{
    public abstract class GameEvent
    {
        public int TriggeredAtTick { get; protected set; }
        public string EventDescription { get; protected set; } = string.Empty;

        public GameEvent(int tick)
        {
            TriggeredAtTick = tick;
        }

        public abstract Task ExecuteAsync(GameEngine engine);
    }
}