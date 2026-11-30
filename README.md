# Zombie Survival Simulation (`zombie_hra`)

Tahová post-apokalyptická survival simulace v **.NET 10** a **ASP.NET Core** s webovým rozhraním (HTML5 Canvas) a podporou **LLM** (Gemini, Ollama, LM Studio, OpenRouter) doplněnou o plnohodnotný offline C# fallback.

## Hlavní mechaniky

* **Tábory a infrastruktura:** Budovy a recepty jsou definované datově v JSONu (`Data/blueprints/`) pomocí komponent (`StatModifier`, `PowerGrid`, `Producer`, `StationProvider`, `HealthAura`, `DefenseTrap`, `ItemOutput`). Tábor bilancuje výrobu a spotřebu elektřiny, sleduje integritu budov po útocích a vyžaduje obsluhu pracovníků (`MaxWorkers`) u produkčních a specializovaných staveb.
* **Dvoustupňové suroviny (`Data/materials.json`):** 24 surovin rozdělených na běžný šrot a přírodní zdroje (Tier 1) a vzácné předválečné či řemeslné komponenty (Tier 2A/2B).
* **Zdraví a psychika:** Místo klasických HP postavy sledují krev (`Blood`), sytost (`Satiety`), zranění a nemoci (`BleedingWound`, `DeepWound`, `Fracture`, `Infection`, `Illness`, `Starvation`). Psychika (`Despair`, `Courage`) reaguje na hlad, zranění, vztahy i paměť událostí.
* **Politika a AI rozhodování:** Skupiny fungují jako `Solo`, `Democracy` nebo `Autocracy` (včetně konfiskace výbavy, zotročování a vzpour). Při setkání skupin rozhoduje LLM nebo offline váhový model o akci (`ALLY`, `TRADE`, `EXTORT`, `ATTACK`, `IGNORE`). C# předfiltr (`BlueprintRecommender`) vybírá pro AI nejvhodnější stavby podle aktuálních potřeb tábora.
* **Vnější hrozby:** Periodické útoky hord zombíků na tábory a riziko přepadení při prohledávání měst (`City`, `Town`).

## Požadavky a spuštění

* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* *(Volitelně)* API klíč pro Google Gemini nebo lokální OpenAI-kompatibilní server (endpoint a modely lze upravit v `zombie_hra/Config/SimulationConfig.cs`)

### 1. Nastavení API klíče (volitelné)

Bez API klíče simulace běží v režimu Offline AI (lze přepínat přímo v horním panelu UI). Pro zapnutí LLM ulož klíč mimo Git:

```bash
cd zombie_hra
dotnet user-secrets init
dotnet user-secrets set "GEMINI_API_KEY" "TVUJ_API_KLIC"
```

Případně nastav proměnnou prostředí `GEMINI_API_KEY`.

### 2. Spuštění aplikace

```bash
cd zombie_hra
dotnet run
```

Aplikace poběží na adrese `http://localhost:5000`.

## Testovací scénáře

V rozbalovacím menu v UI lze načíst připravené situace:

* `default` – náhodný sandbox svět se 16 přeživšími
* `democratic_camp` – 7členná osada se základnou, rolemi a výpravami
* `encounter_duel` – okamžité střetnutí dvou skupin na jednom poli
* `pre_mutiny` – autokratická skupina těsně před vzpourou
* `alliance_test` – dva zranění/hladoví samotáři vhodní ke sloučení
* `project_test` – testování sběru surovin a stavby budovy

## Struktura projektu

```text
zombie_hra/
├── Behaviors/          # Chování skupin (Nomad, Garrison, Expedition)
├── camp/               # Logika táborů, metrik a rolí
├── Config/             # Konfigurace simulace, prompty a šablony vzpomínek
├── Data/
│   ├── materials.json  # Definice surovin, vah a výskytu v biomech
│   └── blueprints/     # JSON definice staveb, zbraní, zbrojí a léků
├── Entity/             # Postavy, statistiky, dovednosti, rysy a vztahy
├── items/              # Databáze předmětů, blueprintů, validátor a doporučovač
├── LLM_settings/       # Komunikace s LLM API a offline rozhodovací logika
├── logs/               # Globální deník událostí
├── map/                # Generování 16x16 mapy a biomů
├── scenarios/          # Předpřipravené herní scénáře
├── wwwroot/            # Webové rozhraní (index.html, style.css, app.js)
└── Program.cs          # Vstupní bod aplikace a API endpointy
```

## Rozšiřování obsahu

Nové recepty a stavby lze přidávat jako JSON záznamy do složky `zombie_hra/Data/blueprints/` bez nutnosti měnit C# kód. Při startu aplikace proběhne validace (`BlueprintDatabase.Validate()`), která ověří existenci všech použitých surovin.