public static class TraitHelper
    {
        private static readonly Dictionary<NpcTrait, NpcTrait> Opposites = new()
        {
            { NpcTrait.Paranoid, NpcTrait.Trusting },
            { NpcTrait.Trusting, NpcTrait.Paranoid },

            { NpcTrait.Ruthless, NpcTrait.Altruistic },
            { NpcTrait.Altruistic, NpcTrait.Ruthless },

            { NpcTrait.Ambitious, NpcTrait.Submissive },
            { NpcTrait.Submissive, NpcTrait.Ambitious },

            { NpcTrait.Aggressive, NpcTrait.Cowardly },
            { NpcTrait.Cowardly, NpcTrait.Aggressive },

            { NpcTrait.Greedy, NpcTrait.Generous },
            { NpcTrait.Generous, NpcTrait.Greedy },

            { NpcTrait.Vengeful, NpcTrait.Forgiving },
            { NpcTrait.Forgiving, NpcTrait.Vengeful }
        };

        public static List<NpcTrait> GenerateRandomTraits(Random rnd, int count = 2)
        {
            var allTraits = Enum.GetValues<NpcTrait>().ToList();
            var result = new List<NpcTrait>();

            while (result.Count < count && allTraits.Count > 0)
            {
                var picked = allTraits[rnd.Next(allTraits.Count)];
                result.Add(picked);

                // Vyřadíme vybraný rys i jeho přímý protiklad
                allTraits.Remove(picked);
                if (Opposites.TryGetValue(picked, out var opposite))
                {
                    allTraits.Remove(opposite);
                }
            }

            return result;
        }
    }





