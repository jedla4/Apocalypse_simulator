using zombie_hra.Entity;
using zombie_hra.items;

namespace zombie_hra
{
    public class CaravanArrivedEvent : GameEvent
    {
        public Party CaravanParty { get; }

        public CaravanArrivedEvent(int tick, Party caravanParty) : base(tick)
        {
            CaravanParty = caravanParty;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (CaravanParty.Behavior is not TradeCaravanBehavior caravan || caravan.TradeCompleted)
                return Task.CompletedTask;

            var alive = CaravanParty.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return Task.CompletedTask;

            var targetCamp = engine.Map.GetChunk(caravan.TargetCampX, caravan.TargetCampY)?.Camp;
            if (targetCamp == null)
            {
                caravan.TradeCompleted = true;
                return Task.CompletedTask;
            }

            var targetOwner = engine.Parties.FirstOrDefault(p => p.Id == targetCamp.OwnerPartyId);
            bool hasLivingHosts = targetOwner != null
                && targetOwner.IsAtHome
                && targetOwner.Members.Any(m => m.CurrentState != EntityState.Dead);

            if (!hasLivingHosts)
            {
                caravan.TradeCompleted = true;
                SimulationLog.Add("TRADE", $"Caravan led by {alive.First().Name} arrived at {targetCamp.Name}, but the camp is abandoned. Returning home.", TriggeredAtTick);
                return Task.CompletedTask;
            }

            bool hostIsHostile = targetOwner!.Governance == GovernanceType.Autocracy
                && targetOwner.Members.Any(m => m.HasTrait(NpcTrait.Ruthless));

            // Nepřátelský hostitel -> předáme do EncounterEvent a označíme obchod za ukončený
            if (hostIsHostile)
            {
                caravan.TradeCompleted = true;
                CaravanParty.CancelDestination();
                targetOwner.CancelDestination();

                foreach (var m in alive) m.CurrentState = EntityState.Confrontation;
                foreach (var m in targetOwner.Members.Where(m => m.CurrentState != EntityState.Dead))
                    m.CurrentState = EntityState.Confrontation;

                engine.EventQueue.Enqueue(new EncounterEvent(TriggeredAtTick, CaravanParty, targetOwner));
                return Task.CompletedTask;
            }

            int swaps = 0;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Item? desired = !string.IsNullOrEmpty(caravan.WantedItemKey)
                    ? targetCamp.Storage.FirstOrDefault(i => string.Equals(i.ItemKey, caravan.WantedItemKey, StringComparison.OrdinalIgnoreCase))
                    : null;

                desired ??= targetCamp.Storage
                    .OfType<FoodItem>()
                    .Where(f => !f.IsSpoiled)
                    .OrderByDescending(f => f.ExpirationTime)
                    .Cast<Item>()
                    .FirstOrDefault()
                    ?? targetCamp.Storage.FirstOrDefault(i => i.Category == ItemCategory.Material || i.Category == ItemCategory.Medical);

                if (desired == null) break;

                NpcEntity? seller = null;
                Item? offered = null;
                foreach (var trader in alive)
                {
                    int foodCount = trader.Inventory.Count(i => i.Category == ItemCategory.Food);
                    offered = trader.Inventory.FirstOrDefault(i =>
                        !string.Equals(i.ItemKey, caravan.WantedItemKey, StringComparison.OrdinalIgnoreCase) &&
                        (i.Category != ItemCategory.Food || foodCount > 1));

                    if (offered != null)
                    {
                        seller = trader;
                        break;
                    }
                }

                if (seller == null || offered == null) break;

                seller.Inventory.Remove(offered);
                targetCamp.Storage.Add(offered);

                targetCamp.Storage.Remove(desired);
                if (!seller.TryAddItem(desired))
                    alive.OrderByDescending(m => m.RemainingCarryWeight).First().TryAddItem(desired);

                swaps++;
            }

            caravan.TradeCompleted = true;
            var leadTrader = alive.First();

            if (swaps > 0)
            {
                SimulationLog.Add("TRADE", $"Caravan led by {leadTrader.Name} completed {swaps} trade(s) with {targetCamp.Name}!", TriggeredAtTick);
                var hostLeader = targetOwner.Members.FirstOrDefault(m => m.CurrentState != EntityState.Dead);
                if (hostLeader != null)
                {
                    leadTrader.ModifyRelationship(hostLeader, +15, +10);
                    hostLeader.ModifyRelationship(leadTrader, +15, +10);
                }
            }
            else
            {
                SimulationLog.Add("TRADE", $"Caravan led by {leadTrader.Name} visited {targetCamp.Name} but found nothing to swap.", TriggeredAtTick);
            }

            EventDescription = $"Tick {TriggeredAtTick}: Caravan completed visit at {targetCamp.Name}.";
            return Task.CompletedTask;
        }
    }
}