using zombie_hra;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;

public static class ScenarioBuilder
{
    public static void LoadScenario(GameEngine engine, string scenarioName, int? seed = null)
    {
        engine.Reset(seed);

        switch (scenarioName.ToLower())
        {
            case "encounter_duel":
                BuildEncounterDuel(engine);
                break;
            case "pre_mutiny":
                BuildPreMutiny(engine);
                break;
            case "crafting_test":
                BuildCraftingTest(engine);
                break;
            case "alliance_test":
                BuildAliance(engine);
                break;
            case "project_test": BuildProjectTest(engine); 
                break;
            case "democratic_camp":
                BuildDemocraticCamp(engine);
                break;
            case "faction_wars":
                BuildFactionWars(engine);
                break;
            default:
                BuildDefaultSandbox(engine);
                break;
            case "industrial_outpost":
                BuildIndustrialOutpost(engine);
                break;
        }

        SimulationLog.Add("SYSTEM", $"Loaded scenario: '{scenarioName}'" + (seed.HasValue ? $" (Seed: {seed})" : ""));
    }

    // Pomocná metoda pro rychlé vytvoření postavy (uprav konstruktor podle tvého NpcEntity.cs)
    private static NpcEntity CreateNpc(string name, int strength, int courage, int despair = 10)
    {
        var npc = new NpcEntity(name, new NpcStats(), 0, 0);
        npc.Stats.Strength = strength;
        npc.Stats.Courage = courage;
        npc.Stats.Despair = despair;
        npc.Stats.Blood = 100;
        npc.Stats.Satiety = 90;
        return npc;
    }

    private static void BuildAliance(GameEngine engine)
    {
        // Samotář A: Krvácející, beze zbraně, má přebytek jídla, hledá bezpečí
        var clara = CreateNpc("Clara", strength: 10, courage: 40, despair: 45);
        clara.Stats.Blood = 75;
        clara.AddCondition(new HealthCondition(ConditionType.BleedingWound, "Bleeding Cut", 35));
        clara.Stats.Satiety = 85;
        clara.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        clara.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        clara.AddMemory(0, "SURVIVAL", "Barely escaped zombies alone. Traveling solo is a death sentence.");

        // Samotář B: Ozbrojený, ale hladový, hledá spolehlivého parťáka
        var david = CreateNpc("David", strength: 15, courage: 65, despair: 40);
        david.Stats.Blood = 90;
        david.Stats.Satiety = 30;
        david.Inventory.Add(new WeaponItem("Hunting Rifle", 25, 25, 30));
        david.EvaluateAndEquipBestGear();
        david.AddMemory(0, "SURVIVAL", "Running out of food. Need a trustworthy partner to watch my back.");

        clara.ModifyRelationship(david, trustChange: +35, respectChange: +25);
        david.ModifyRelationship(clara, trustChange: +35, respectChange: +25);

        var partyA = new Party(clara) { CurrentChunkX = 8, CurrentChunkY = 8 };
        partyA.UpdatePartyStructure();

        var partyB = new Party(david) { CurrentChunkX = 8, CurrentChunkY = 8 };
        partyB.UpdatePartyStructure();

        engine.Parties.Add(partyA);
        engine.Parties.Add(partyB);
    }

    // SCÉNÁŘ 1: Okamžité setkání dvou skupin na [8, 8] (ideální pro test LLM)
    private static void BuildEncounterDuel(GameEngine engine)
    {
        // Skupina A: Brutální autokrat + jeho otrok
        var warlord = CreateNpc("Viktor", strength: 25, courage: 90, despair: 5);
        warlord.Inventory.Add(new WeaponItem("Loaded Shotgun", 150, 40, 15));
        warlord.Inventory.Add(new ArmorItem("Kevlar Vest", 100, 25, 50));
        warlord.EvaluateAndEquipBestGear();

        var slave = CreateNpc("Marek", strength: 10, courage: 20, despair: 80);
        slave.Role = PartyRole.Slave;
        slave.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));

        var partyA = new Party(warlord) { CurrentChunkX = 8, CurrentChunkY = 8 };
        partyA.AddMember(slave);
        partyA.UpdatePartyStructure();

        // Skupina B: Vyrovnaná demokratická dvojice se zásobami
        var anna = CreateNpc("Anna", strength: 15, courage: 65, despair: 15);
        anna.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        anna.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        anna.EvaluateAndEquipBestGear();

        var petr = CreateNpc("Petr", strength: 16, courage: 60, despair: 15);
        petr.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        petr.Inventory.Add(new MedicalItem("First Aid Kit", 40, 50));
        petr.EvaluateAndEquipBestGear();

        warlord.Traits = new() { NpcTrait.Ruthless, NpcTrait.Ambitious };
        slave.Traits = new() { NpcTrait.Submissive, NpcTrait.Cowardly };
        anna.Traits = new() { NpcTrait.Ruthless, NpcTrait.Ambitious };
        petr.Traits = new() { NpcTrait.Ruthless, NpcTrait.Ambitious };

        var partyB = new Party(anna) { CurrentChunkX = 8, CurrentChunkY = 8 };
        partyB.AddMember(petr);
        partyB.UpdatePartyStructure();

        engine.Parties.Add(partyA);
        engine.Parties.Add(partyB);
    }

    // SCÉNÁŘ 2: Diktatura na pokraji vzpoury
    private static void BuildPreMutiny(GameEngine engine)
    {
        var tyrant = CreateNpc("Brutus", strength: 30, courage: 95, despair: 0);
        tyrant.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        tyrant.EvaluateAndEquipBestGear();

        var rebel1 = CreateNpc("Jan", strength: 18, courage: 70, despair: 75);
        rebel1.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        rebel1.EvaluateAndEquipBestGear();

        var rebel2 = CreateNpc("Eva", strength: 18, courage: 75, despair: 75);
        rebel2.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        rebel2.EvaluateAndEquipBestGear();

        var slave = CreateNpc("Tomas", strength: 10, courage: 30, despair: 90);
        slave.Role = PartyRole.Slave;

        var party = new Party(tyrant) { CurrentChunkX = 8, CurrentChunkY = 8 };
        party.AddMember(rebel1);
        party.AddMember(rebel2);
        party.AddMember(slave);
        party.UpdatePartyStructure();

        engine.Parties.Add(party);
    }

    // SCÉNÁŘ 3: Testování craftingu
    private static void BuildCraftingTest(GameEngine engine)
    {
        var crafter = CreateNpc("Karel", strength: 15, courage: 50);

        var party = new Party(crafter) { CurrentChunkX = 5, CurrentChunkY = 5 };
        party.UpdatePartyStructure();
        engine.Parties.Add(party);
    }

    // SCÉNÁŘ 4: Klasický náhodný svět (sem si můžeš přesunout svůj původní spawn z Program.cs)
    private static void BuildDefaultSandbox(GameEngine engine)
    {
        string[] names = { "Alex", "Bara", "Cyril", "Dana", "Emil", "Filip" };
        foreach (var name in names)
        {
            var npc = CreateNpc(name, engine.Random.Next(10, 22), engine.Random.Next(30, 80));
            var party = new Party(npc)
            {
                CurrentChunkX = engine.Random.Next(0, SimulationConfig.MapSize),
                CurrentChunkY = engine.Random.Next(0, SimulationConfig.MapSize)
            };
            party.UpdatePartyStructure();
            engine.Parties.Add(party);
        }
    }
    
    private static void BuildProjectTest(GameEngine engine)
    {
        const int baseX = 7;
        const int baseY = 6;

        // Inženýr: vysoký Crafting (zrychlí stavbu) + vyšší Strength (větší nosnost batohu)
        var tomas = CreateNpc("Tomáš", strength: 20, courage: 65, despair: 10);
        tomas.ChunkX = baseX;
        tomas.ChunkY = baseY;
        tomas.Skills.Crafting = 5;
        tomas.Skills.Combat = 3;
        tomas.Traits = new() { NpcTrait.Altruistic, NpcTrait.Aggressive };
        tomas.Inventory.Add(new WeaponItem("Crowbar", 20, 12, 40));
        tomas.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        tomas.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        tomas.Inventory.Add(new MaterialItem("Timber Log", "wood", weight: 2.5, value: 8));
        tomas.Inventory.Add(new MaterialItem("Timber Log", "wood", weight: 2.5, value: 8));
        tomas.EvaluateAndEquipBestGear();

        // Sběračka & medička: vysoký Scavenging (rychle najde sklo a semena)
        var eva = CreateNpc("Eva", strength: 14, courage: 60, despair: 10);
        eva.ChunkX = baseX;
        eva.ChunkY = baseY;
        eva.Skills.Scavenging = 5;
        eva.Skills.Medicine = 4;
        eva.Traits = new() { NpcTrait.Trusting, NpcTrait.Generous };
        eva.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        eva.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        eva.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        eva.Inventory.Add(new MaterialItem("Wild Seeds", "seeds", weight: 0.2, value: 15));
        eva.EvaluateAndEquipBestGear();

        var party = new Party(tomas)
        {
        };
        party.SettleHere(engine.Map, 0);
        party.AddMember(eva);

        // Znalost receptu a aktivní dlouhodobý projekt: Skleník
        party.KnownBlueprints.Add("greenhouse");
        party.KnownBlueprints.Add("rain_collector");
        party.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.BuildProject,
            TargetBlueprintId = "greenhouse",
            Reason = "Need a sustainable food source for our camp.",
            StartedAtTick = 0,
            ExpiresAtTick = 120
        };
        party.CurrentProject = new ActiveProject("greenhouse", baseX, baseY);

        party.UpdatePartyStructure();
        engine.Parties.Add(party);
    }
    private static void BuildDemocraticCamp(GameEngine engine)
    {
        // [9, 7] je Forest přímo nad Water [9, 8] a blízko City [8, 6]
        const int baseX = 9;
        const int baseY = 7;

        // 1. Obránce a neformální vůdce (zůstává doma)
        var martin = CreateNpc("Martin", strength: 18, courage: 70, despair: 10);
        martin.ChunkX = baseX; martin.ChunkY = baseY;
        martin.Stats.Archetype = "Bývalý policista";
        martin.Skills.Combat = 4; martin.Skills.Scavenging = 2;
        martin.Traits = new() { NpcTrait.Altruistic, NpcTrait.Forgiving };
        martin.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        martin.Inventory.Add(new ArmorItem("Leather Jacket", 20, 5, 40));
        martin.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        martin.EvaluateAndEquipBestGear();

        // 2. Druhá obránkyně (vyrovnává sílu -> stabilní Demokracie)
        var petra = CreateNpc("Petra", strength: 17, courage: 68, despair: 10);
        petra.ChunkX = baseX; petra.ChunkY = baseY;
        petra.Stats.Archetype = "Sportovkyně";
        petra.Skills.Combat = 4; petra.Skills.Scavenging = 2;
        petra.Traits = new() { NpcTrait.Trusting, NpcTrait.Generous };
        petra.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        petra.Inventory.Add(new ArmorItem("Motorcycle Helmet", 35, 10, 30));
        petra.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        petra.EvaluateAndEquipBestGear();

        // 3. Hlavní inženýr (staví a craftí v táboře)
        var ondrej = CreateNpc("Ondřej", strength: 18, courage: 55, despair: 10);
        ondrej.ChunkX = baseX; ondrej.ChunkY = baseY;
        ondrej.Stats.Archetype = "Mechanik";
        ondrej.Skills.Crafting = 5; ondrej.Skills.Combat = 2; ondrej.Skills.Scavenging = 2;
        ondrej.Traits = new() { NpcTrait.Altruistic, NpcTrait.Trusting };
        ondrej.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        ondrej.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        ondrej.EvaluateAndEquipBestGear();

        // 4. Medička (léčí posádku i navrátilce z výprav)
        var tereza = CreateNpc("Tereza", strength: 12, courage: 45, despair: 15);
        tereza.ChunkX = baseX; tereza.ChunkY = baseY;
        tereza.Stats.Archetype = "Zdravotní sestra";
        tereza.Skills.Medicine = 5; tereza.Skills.Crafting = 3; tereza.Skills.Scavenging = 2;
        tereza.Traits = new() { NpcTrait.Altruistic, NpcTrait.Generous };
        tereza.Inventory.Add(new WeaponItem("Rusty Pipe", 10, 5, 20));
        tereza.Inventory.Add(new MedicalItem("First Aid Kit", 40, 50));
        tereza.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        tereza.EvaluateAndEquipBestGear();

        // 5. Charismatický mluvčí (tlumí zoufalství v demokracii)
        var filip = CreateNpc("Filip", strength: 14, courage: 55, despair: 5);
        filip.ChunkX = baseX; filip.ChunkY = baseY;
        filip.Stats.Archetype = "Učitel";
        filip.Skills.Charisma = 5; filip.Skills.Combat = 2; filip.Skills.Scavenging = 2;
        filip.Traits = new() { NpcTrait.Trusting, NpcTrait.Forgiving };
        filip.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        filip.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
        filip.EvaluateAndEquipBestGear();

        // 6. Průzkumník #1 (vysoký Scavenging -> vyrazí na výpravu)
        var jakub = CreateNpc("Jakub", strength: 16, courage: 75, despair: 10);
        jakub.ChunkX = baseX; jakub.ChunkY = baseY;
        jakub.Stats.Archetype = "Kurýr";
        jakub.Skills.Scavenging = 5; jakub.Skills.Combat = 3;
        jakub.Traits = new() { NpcTrait.Generous, NpcTrait.Trusting };
        jakub.Inventory.Add(new WeaponItem("Crowbar", 20, 12, 40));
        jakub.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        jakub.EvaluateAndEquipBestGear();

        // 7. Průzkumnice #2 (vyrazí s Jakubem na výpravu)
        var klara = CreateNpc("Klára", strength: 13, courage: 70, despair: 10);
        klara.ChunkX = baseX; klara.ChunkY = baseY;
        klara.Stats.Archetype = "Horolezkyně";
        klara.Skills.Scavenging = 5; klara.Skills.Combat = 2; klara.Skills.Medicine = 3;
        klara.Traits = new() { NpcTrait.Altruistic, NpcTrait.Forgiving };
        klara.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        klara.Inventory.Add(new FoodItem("Military Ration (MRE)", 50, 75, 9999));
        klara.EvaluateAndEquipBestGear();

        // Sestavení skupiny a založení tábora
        var party = new Party(martin)
        {
            CurrentChunkX = baseX,
            CurrentChunkY = baseY
        };

        party.AddMember(petra);
        party.AddMember(ondrej);
        party.AddMember(tereza);
        party.AddMember(filip);
        party.AddMember(jakub);
        party.AddMember(klara);



        var camp = party.SettleHere(engine.Map, 0);
        if (camp != null)
        {
            camp.Name = "Riverbend Settlement";
            camp.AddStructure("rain_collector");

            // Počáteční zásoby ve skladu tábora
            for (int i = 0; i < 6; i++)
                camp.Storage.Add(new FoodItem("Can of Beans", 15, 30, 9999));

            for (int i = 0; i < 4; i++)
                camp.Storage.Add(new MaterialItem("Wooden Planks", "wood", weight: 2.5, value: 3));

            for (int i = 0; i < 3; i++)
                camp.Storage.Add(new MaterialItem("Scrap Metal", "scrap_metal", weight: 2.0, value: 5));

            camp.Storage.Add(new MaterialItem("Packet of Seeds", "seeds", weight: 0.1, value: 20));
        }

        // Znalosti a rozběhnutý projekt (aby rovnou vyslali 2člennou výpravu pro sklo/dřevo)
        party.KnownBlueprints.Add("rain_collector");
        party.KnownBlueprints.Add("greenhouse");
        party.KnownBlueprints.Add("hydro_plant");
        party.KnownBlueprints.Add("scrap_vest");
        party.KnownBlueprints.Add("palisade");
        party.KnownBlueprints.Add("workshop");
        party.KnownBlueprints.Add("field_infirmary");
        party.KnownBlueprints.Add("bunk_shelter");
        party.KnownBlueprints.Add("barbed_wire_perimeter");
        party.KnownBlueprints.Add("sanitation_latrine");

        party.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.BuildProject,
            TargetBlueprintId = "greenhouse",
            Reason = "A large settlement needs a reliable food supply.",
            StartedAtTick = 0,
            ExpiresAtTick = 120
        };
        party.CurrentProject = new ActiveProject("greenhouse", baseX, baseY);

        party.UpdatePartyStructure();
        engine.Parties.Add(party);
        camp?.ReassignRoles(party, engine.Parties);
    }

    private static void BuildFactionWars(GameEngine engine)
    {
        // === 1. RIVERBEND SETTLEMENT [9, 7] (Demokracie, potřebuje sklo, má přebytek jídla a dřeva) ===
        const int rbX = 9, rbY = 7;

        var martin = CreateNpc("Martin", strength: 18, courage: 65, despair: 10);
        martin.ChunkX = rbX; martin.ChunkY = rbY;
        martin.Stats.Archetype = "Bývalý policista";
        martin.Skills.Combat = 4; martin.Skills.Charisma = 3;
        martin.Traits = new() { NpcTrait.Altruistic, NpcTrait.Forgiving };
        martin.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        martin.Inventory.Add(new ArmorItem("Leather Jacket", 20, 5, 40));
        martin.EvaluateAndEquipBestGear();

        var petra = CreateNpc("Petra", strength: 17, courage: 60, despair: 10);
        petra.ChunkX = rbX; petra.ChunkY = rbY;
        petra.Stats.Archetype = "Sportovkyně";
        petra.Skills.Combat = 4; petra.Skills.Medicine = 3;
        petra.Traits = new() { NpcTrait.Trusting, NpcTrait.Generous };
        petra.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        petra.EvaluateAndEquipBestGear();

        var ondrej = CreateNpc("Ondřej", strength: 16, courage: 55, despair: 10);
        ondrej.ChunkX = rbX; ondrej.ChunkY = rbY;
        ondrej.Stats.Archetype = "Mechanik";
        ondrej.Skills.Crafting = 5; ondrej.Skills.Scavenging = 2;
        ondrej.Traits = new() { NpcTrait.Altruistic, NpcTrait.Trusting };
        ondrej.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        ondrej.EvaluateAndEquipBestGear();

        var filip = CreateNpc("Filip", strength: 15, courage: 65, despair: 5);
        filip.ChunkX = rbX; filip.ChunkY = rbY;
        filip.Stats.Archetype = "Obchodník";
        filip.Skills.Charisma = 5; filip.Skills.Scavenging = 4; filip.Skills.Combat = 2;
        filip.Traits = new() { NpcTrait.Trusting, NpcTrait.Generous };
        filip.Inventory.Add(new WeaponItem("Crowbar", 20, 12, 40));
        filip.EvaluateAndEquipBestGear();

        var tereza = CreateNpc("Tereza", strength: 13, courage: 50, despair: 10);
        tereza.ChunkX = rbX; tereza.ChunkY = rbY;
        tereza.Stats.Archetype = "Zdravotní sestra";
        tereza.Skills.Medicine = 5; tereza.Skills.Crafting = 3;
        tereza.Traits = new() { NpcTrait.Altruistic, NpcTrait.Forgiving };
        tereza.Inventory.Add(new MedicalItem("First Aid Kit", 40, 50));
        tereza.EvaluateAndEquipBestGear();

        var riverbendParty = new Party(martin) { CurrentChunkX = rbX, CurrentChunkY = rbY };
        riverbendParty.AddMember(petra);
        riverbendParty.AddMember(ondrej);
        riverbendParty.AddMember(filip);
        riverbendParty.AddMember(tereza);

        var rbCamp = riverbendParty.SettleHere(engine.Map, 0);
        if (rbCamp != null)
        {
            rbCamp.Name = "Riverbend Settlement";
            rbCamp.AddStructure("rain_collector");
            rbCamp.AddStructure("palisade");

            for (int i = 0; i < 14; i++) rbCamp.Storage.Add(new FoodItem("Can of Beans", 15, 30, 9999));
            for (int i = 0; i < 8; i++) rbCamp.Storage.Add(MaterialDatabase.CreateItem("wood"));
            for (int i = 0; i < 4; i++) rbCamp.Storage.Add(MaterialDatabase.CreateItem("scrap_metal"));
            for (int i = 0; i < 3; i++) rbCamp.Storage.Add(MaterialDatabase.CreateItem("seeds"));
        }

        riverbendParty.KnownBlueprints.UnionWith(new[] { "rain_collector", "palisade", "greenhouse", "workshop", "root_cellar" });
        riverbendParty.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.BuildProject,
            TargetBlueprintId = "greenhouse",
            Reason = "We need glass to finish our greenhouse.",
            StartedAtTick = 0,
            ExpiresAtTick = 120
        };
        riverbendParty.CurrentProject = new ActiveProject("greenhouse", rbX, rbY);
        riverbendParty.UpdatePartyStructure();
        engine.Parties.Add(riverbendParty);

        // === 2. PINEWOOD TRADING POST [12, 5] (Demokracie, má sklo a palivo, potřebuje dřevo) ===
        const int pwX = 12, pwY = 5;

        var klara = CreateNpc("Klára", strength: 16, courage: 65, despair: 10);
        klara.ChunkX = pwX; klara.ChunkY = pwY;
        klara.Stats.Archetype = "Kurýrka";
        klara.Skills.Charisma = 5; klara.Skills.Scavenging = 4; klara.Skills.Combat = 3;
        klara.Traits = new() { NpcTrait.Generous, NpcTrait.Trusting };
        klara.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        klara.EvaluateAndEquipBestGear();

        var jakub = CreateNpc("Jakub", strength: 17, courage: 60, despair: 10);
        jakub.ChunkX = pwX; jakub.ChunkY = pwY;
        jakub.Stats.Archetype = "Bývalý voják";
        jakub.Skills.Combat = 4; jakub.Skills.Crafting = 3;
        jakub.Traits = new() { NpcTrait.Trusting, NpcTrait.Forgiving };
        jakub.Inventory.Add(new WeaponItem("Hunting Knife", 45, 15, 40));
        jakub.EvaluateAndEquipBestGear();

        var lucie = CreateNpc("Lucie", strength: 14, courage: 55, despair: 10);
        lucie.ChunkX = pwX; lucie.ChunkY = pwY;
        lucie.Stats.Archetype = "Zdravotník";
        lucie.Skills.Medicine = 4; lucie.Skills.Crafting = 4;
        lucie.Traits = new() { NpcTrait.Altruistic, NpcTrait.Generous };
        lucie.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        lucie.EvaluateAndEquipBestGear();

        var david = CreateNpc("David", strength: 15, courage: 55, despair: 10);
        david.ChunkX = pwX; david.ChunkY = pwY;
        david.Stats.Archetype = "Dělník";
        david.Skills.Crafting = 4; david.Skills.Scavenging = 3;
        david.Traits = new() { NpcTrait.Trusting, NpcTrait.Altruistic };
        david.Inventory.Add(new WeaponItem("Crowbar", 20, 12, 40));
        david.EvaluateAndEquipBestGear();

        var pinewoodParty = new Party(klara) { CurrentChunkX = pwX, CurrentChunkY = pwY };
        pinewoodParty.AddMember(jakub);
        pinewoodParty.AddMember(lucie);
        pinewoodParty.AddMember(david);

        var pwCamp = pinewoodParty.SettleHere(engine.Map, 0);
        if (pwCamp != null)
        {
            pwCamp.Name = "Pinewood Trading Post";
            pwCamp.AddStructure("workshop");

            for (int i = 0; i < 12; i++) pwCamp.Storage.Add(new FoodItem("Can of Beans", 15, 30, 9999));
            for (int i = 0; i < 8; i++) pwCamp.Storage.Add(MaterialDatabase.CreateItem("glass"));
            for (int i = 0; i < 4; i++) pwCamp.Storage.Add(MaterialDatabase.CreateItem("fuel"));
            for (int i = 0; i < 4; i++) pwCamp.Storage.Add(MaterialDatabase.CreateItem("scrap_metal"));
        }

        pinewoodParty.KnownBlueprints.UnionWith(new[] { "palisade", "workshop", "rain_collector", "root_cellar" });
        pinewoodParty.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.BuildProject,
            TargetBlueprintId = "palisade",
            Reason = "We need wooden planks to fortify our trading post.",
            StartedAtTick = 0,
            ExpiresAtTick = 120
        };
        pinewoodParty.CurrentProject = new ActiveProject("palisade", pwX, pwY);
        pinewoodParty.UpdatePartyStructure();
        engine.Parties.Add(pinewoodParty);

        // === 3. IRON FIST CITADEL [5, 6] (Autokracie, agresivní nájezdníci) ===
        const int ifX = 5, ifY = 6;

        var viktor = CreateNpc("Viktor", strength: 28, courage: 95, despair: 5);
        viktor.ChunkX = ifX; viktor.ChunkY = ifY;
        viktor.Stats.Archetype = "Bývalý voják";
        viktor.Skills.Combat = 5; viktor.Skills.Charisma = 3;
        viktor.Traits = new() { NpcTrait.Ruthless, NpcTrait.Aggressive };
        viktor.Inventory.Add(new WeaponItem("Loaded Shotgun", 150, 40, 25));
        viktor.Inventory.Add(new ArmorItem("Kevlar Vest", 100, 25, 50));
        viktor.EvaluateAndEquipBestGear();

        var borek = CreateNpc("Bořek", strength: 16, courage: 80, despair: 15);
        borek.ChunkX = ifX; borek.ChunkY = ifY;
        borek.Stats.Archetype = "Otrlý samotář";
        borek.Skills.Combat = 4; borek.Skills.Scavenging = 3;
        borek.Traits = new() { NpcTrait.Aggressive, NpcTrait.Greedy };
        borek.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        borek.Inventory.Add(new ArmorItem("Leather Jacket", 20, 5, 40));
        borek.EvaluateAndEquipBestGear();

        var radek = CreateNpc("Radek", strength: 16, courage: 75, despair: 15);
        radek.ChunkX = ifX; radek.ChunkY = ifY;
        radek.Stats.Archetype = "Otrlý samotář";
        radek.Skills.Combat = 4; radek.Skills.Crafting = 2;
        radek.Traits = new() { NpcTrait.Ruthless, NpcTrait.Vengeful };
        radek.Inventory.Add(new WeaponItem("Baseball Bat", 25, 10, 30));
        radek.EvaluateAndEquipBestGear();

        var hana = CreateNpc("Hana", strength: 14, courage: 60, despair: 20);
        hana.ChunkX = ifX; hana.ChunkY = ifY;
        hana.Stats.Archetype = "Zdravotník";
        hana.Skills.Medicine = 4; hana.Skills.Crafting = 3;
        hana.Traits = new() { NpcTrait.Submissive, NpcTrait.Paranoid };
        hana.Inventory.Add(new WeaponItem("Rusty Pipe", 10, 5, 20));
        hana.EvaluateAndEquipBestGear();

        var marek = CreateNpc("Marek", strength: 12, courage: 20, despair: 40);
        marek.ChunkX = ifX; marek.ChunkY = ifY;
        marek.Role = PartyRole.Slave;
        marek.Traits = new() { NpcTrait.Submissive, NpcTrait.Cowardly };

        var ironFistParty = new Party(viktor) { CurrentChunkX = ifX, CurrentChunkY = ifY };
        ironFistParty.AddMember(borek);
        ironFistParty.AddMember(radek);
        ironFistParty.AddMember(hana);
        ironFistParty.AddMember(marek);

        var ifCamp = ironFistParty.SettleHere(engine.Map, 0);
        if (ifCamp != null)
        {
            ifCamp.Name = "Iron Fist Citadel";
            ifCamp.AddStructure("spike_barricade");

            for (int i = 0; i < 10; i++) ifCamp.Storage.Add(new FoodItem("Can of Beans", 15, 30, 9999));
            for (int i = 0; i < 4; i++) ifCamp.Storage.Add(MaterialDatabase.CreateItem("scrap_metal"));
        }

        ironFistParty.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.RaidAndDominate,
            Reason = "Take supplies from weaker settlements by force.",
            StartedAtTick = 0,
            ExpiresAtTick = 120
        };
        ironFistParty.UpdatePartyStructure();
        engine.Parties.Add(ironFistParty);

        rbCamp?.ReassignRoles(riverbendParty, engine.Parties);
        pwCamp?.ReassignRoles(pinewoodParty, engine.Parties);
        ifCamp?.ReassignRoles(ironFistParty, engine.Parties);
    }
    private static void BuildIndustrialOutpost(GameEngine engine)
    {
        // [9, 7] je Forest u vody [9, 8] a hned vedle City [8, 6]
        const int baseX = 9, baseY = 7;

        var specs = new (string Name, string Arch, int Str, int Cour, int Cmb, int Med, int Scv, int Crf, int Cha, NpcTrait T1, NpcTrait T2, string Wpn, int WpnDmg, string? Arm, int ArmDef, string? Pack, double PackKg)[]
        {
        ("Adam",   "Bývalý voják",     20, 75, 5, 2, 2, 2, 3, NpcTrait.Altruistic, NpcTrait.Forgiving, "Hunting Knife", 15, "Kevlar Vest",       25, "Hiking Backpack",   18),
        ("Barbora","Bývalá policistka",19, 72, 5, 3, 2, 2, 2, NpcTrait.Trusting,   NpcTrait.Generous,  "Hunting Knife", 15, "Kevlar Vest",       25, "Hiking Backpack",   18),
        ("Cyril",  "Strážný",          18, 70, 4, 2, 2, 2, 2, NpcTrait.Altruistic, NpcTrait.Trusting,  "Spiked Bat",    18, "Leather Jacket",     5, "School Backpack",    8),
        ("Daniel", "Hlavní inženýr",   18, 60, 2, 1, 2, 5, 2, NpcTrait.Trusting,   NpcTrait.Forgiving, "Crowbar",       12, "Leather Jacket",     5, "Hiking Backpack",   18),
        ("Eliška", "Chemička",         15, 55, 2, 3, 2, 5, 3, NpcTrait.Altruistic, NpcTrait.Generous,  "Baseball Bat",  10, "Leather Jacket",     5, "School Backpack",    8),
        ("Franta", "Agronom",          17, 55, 2, 3, 2, 4, 2, NpcTrait.Generous,   NpcTrait.Forgiving, "Baseball Bat",  10, null,                 0, "School Backpack",    8),
        ("Gábina", "Zdravotní sestra", 14, 50, 1, 5, 2, 3, 4, NpcTrait.Altruistic, NpcTrait.Trusting,  "Rusty Pipe",     5, null,                 0, "School Backpack",    8),
        ("Honza",  "Učitel",           15, 55, 2, 4, 2, 2, 5, NpcTrait.Forgiving,  NpcTrait.Generous,  "Baseball Bat",  10, null,                 0, null,                 0),
        ("Ivana",  "Průzkumnice",      17, 80, 4, 2, 5, 2, 3, NpcTrait.Trusting,   NpcTrait.Generous,  "Hunting Knife", 15, "Motorcycle Helmet", 10, "Military Rucksack", 30),
        ("Jakub",  "Kurýr",            18, 80, 4, 3, 5, 2, 3, NpcTrait.Altruistic, NpcTrait.Forgiving, "Hunting Knife", 15, "Motorcycle Helmet", 10, "Military Rucksack", 30)
        };

        var members = new List<NpcEntity>();
        foreach (var s in specs)
        {
            var npc = CreateNpc(s.Name, strength: s.Str, courage: s.Cour, despair: 5);
            npc.ChunkX = baseX;
            npc.ChunkY = baseY;
            npc.Stats.Archetype = s.Arch;
            npc.Skills.Combat = s.Cmb;
            npc.Skills.Medicine = s.Med;
            npc.Skills.Scavenging = s.Scv;
            npc.Skills.Crafting = s.Crf;
            npc.Skills.Charisma = s.Cha;
            npc.Traits = new() { s.T1, s.T2 };

            npc.Inventory.Add(new WeaponItem(s.Wpn, 35, s.WpnDmg, 50));
            if (s.Arm != null)
                npc.Inventory.Add(new ArmorItem(s.Arm, 40, s.ArmDef, 50));
            if (s.Pack != null)
                npc.Inventory.Add(new BackpackItem(s.Pack, 45, s.PackKg, 60, weight: s.PackKg >= 30 ? 2.0 : 1.0));

            npc.Inventory.Add(new FoodItem("Can of Beans", 15, 30, 9999));
            npc.EvaluateAndEquipBestGear();
            members.Add(npc);
        }

        var party = new Party(members[0]) { CurrentChunkX = baseX, CurrentChunkY = baseY };
        for (int i = 1; i < members.Count; i++)
            party.AddMember(members[i]);

        var camp = party.SettleHere(engine.Map, 0);
        if (camp != null)
        {
            camp.Name = "Ironwood Outpost";

            // 13/13 budov (plný limit pro 10 lidí) -> otestuje upgrady i plynulý chod generátoru
            string[] initialStructures =
            {
            "diesel_generator",
            "workshop",
            "chemistry_lab",
            "powered_fridge",
            "greenhouse",
            "smokehouse",
            "field_infirmary",
            "wooden_watchtower",
            "palisade",
            "barbed_wire_perimeter",
            "bunk_shelter",
            "sanitation_latrine",
            "rain_collector"
        };

            foreach (var id in initialStructures)
                camp.AddStructure(id);

            // Zásoby ve skladu (jen 2 ks fuel -> hned se spustí proaktivní výprava pro palivo)
            for (int i = 0; i < 2; i++) camp.Storage.Add(MaterialDatabase.CreateItem("fuel"));
            for (int i = 0; i < 22; i++) camp.Storage.Add(new FoodItem("Can of Beans", 15, 30, 9999));
            for (int i = 0; i < 6; i++) camp.Storage.Add(new FoodItem("Fresh Vegetables", 20, 25, 25));
            for (int i = 0; i < 6; i++) camp.Storage.Add(MaterialDatabase.CreateItem("wood"));
            for (int i = 0; i < 8; i++) camp.Storage.Add(MaterialDatabase.CreateItem("stone"));
            for (int i = 0; i < 8; i++) camp.Storage.Add(MaterialDatabase.CreateItem("scrap_metal"));
            for (int i = 0; i < 4; i++) camp.Storage.Add(MaterialDatabase.CreateItem("electric_scrap"));
            for (int i = 0; i < 2; i++) camp.Storage.Add(MaterialDatabase.CreateItem("steel_plate"));
            for (int i = 0; i < 2; i++) camp.Storage.Add(MaterialDatabase.CreateItem("cement"));
            for (int i = 0; i < 3; i++) camp.Storage.Add(new MedicalItem("First Aid Kit", 40, 50));

            // Jeden náhradní batoh ve skladu (Honza bez batohu si ho hned vezme)
            camp.Storage.Add(new BackpackItem("Hiking Backpack", 45, 18.0, 60, weight: 1.2));
        }

        // Zná základní stavby + 2 upgrady (reinforced_concrete_wall, searchlight_tower);
        // ostatní high-tech plány (walk_in_freezer, electric_fence, blacksmith_forge) musí najít výpravy ve městech
        party.KnownBlueprints.UnionWith(new[]
        {
        "diesel_generator", "workshop", "chemistry_lab", "powered_fridge",
        "greenhouse", "smokehouse", "field_infirmary", "wooden_watchtower",
        "palisade", "barbed_wire_perimeter", "bunk_shelter", "sanitation_latrine",
        "rain_collector", "reinforced_concrete_wall", "searchlight_tower",
        "scrap_machete", "scrap_vest", "reinforced_hiking_pack"
    });

        party.LongTermGoal = new LongTermGoal
        {
            Type = LongTermGoalType.SurviveAndExplore,
            Reason = "Maintaining power grid and planning camp upgrades.",
            StartedAtTick = 0,
            ExpiresAtTick = 1
        };

        party.UpdatePartyStructure();
        engine.Parties.Add(party);
        camp?.ReassignRoles(party, engine.Parties);
        camp?.AssignWorkersToStructures(party);
    }
}