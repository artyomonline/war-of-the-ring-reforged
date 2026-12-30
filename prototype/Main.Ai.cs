using Reforged.Simulation;
using System.Text.Json;
using Reforged.Presentation;

/// <summary>The skirmish bots: source rules and personalities from the cache, a bot on every start base but the
/// player's (every base while observing). --bots=Gimli,Aragorn,... names each side's personality by player slot,
/// --ai-personality=&lt;file stem&gt; sets the rest (default the medium adapter); either may add traits,
/// --bots=Gimli+Defender,Aragorn+Rusher+Marksman (build-51). --no-ai keeps the enemies passive, as do the smokes
/// written for a passive enemy.</summary>
public partial class Main
{
    private bool _noAi;
    private string _aiPersonality = "";
    /// <summary>The first enemy side, the one the two-player smokes fight.</summary>
    private const int AiTeam = 1;

    private bool PassiveEnemyFixture => _skirmishSmoke || _constructionSmoke || _structureSmoke || _productionSmoke || _placementSmoke
        || _dwarfHallSmoke || _minimapSmoke || _frodoSmoke || _techSmoke || _tier2Smoke || _evilSmoke || _researchSmoke || _siegeSmoke || _defenseSmoke || _victorySmoke;

    private void LoadSkirmishAi(JsonElement data)
    {
        // build-27 adds the AI rules.
        if (!data.TryGetProperty("ai",out var ai))
            throw new InvalidOperationException("The rules give no AI tables");
        var world = _world!;
        foreach (var item in ai.GetProperty("buildings").EnumerateObject().Where(b => Loaded(b.Name)))
            world.AiBuildings.Add(item.Name,new(item.Value.GetProperty("class").GetString()!,item.Value.GetProperty("must_have_first_pass").GetBoolean(),
                item.Value.GetProperty("max_default").GetInt32(),item.Value.GetProperty("lower_priority_if_exists").GetBoolean()));
        foreach (var item in ai.GetProperty("units").EnumerateObject().Where(u => Loaded(u.Name)))
            world.AiUnits.Add(item.Name,new(item.Value.GetProperty("never_add").GetBoolean(),item.Value.GetProperty("assault").GetInt32()));
        var assault = ai.GetProperty("war_parties").GetProperty("ASSAULT");
        if (ai.GetProperty("war_parties").TryGetProperty("RAIDING",out var raiding))
            world.AiRaidParty = new(raiding.GetProperty("min_size").GetInt32(),raiding.GetProperty("max_size").GetInt32(),0);
        if (ai.GetProperty("war_parties").TryGetProperty("PLACEOFPOWERSCOUT",out var scout))
            world.AiPlaceParty = new(scout.GetProperty("min_size").GetInt32(),scout.GetProperty("max_size").GetInt32(),0);
        world.AiAssaultParty = new(assault.GetProperty("min_size").GetInt32(),assault.GetProperty("max_size").GetInt32(),
            assault.GetProperty("members").EnumerateArray().Where(m => m.GetProperty("kind").GetString() == "melee").Sum(m => m.GetProperty("share_ppm").GetInt32()));
        // Every side without a person at the keyboard pursues the enemies its idle units notice, unless a bot runs it:
        // a bot's idle soldiers guard instead (build-50).
        world.AggressiveIdleTeams.Clear();
        // On the Sandbox map one person commands both sides (build-56): no bots, and no idle units give chase.
        if (_sandboxMap) return;
        if (_campaign == null) world.AggressiveIdleTeams.UnionWith(world.Contenders.Where(t => !PersonPlays(t)));
        if (_campaign == null && (_noAi || PassiveEnemyFixture && !_observing)) return;
        string fallback = ai.GetProperty("default_personality").GetString()!;
        var botOptions=ai.GetProperty("personalities").EnumerateArray()
            .Select(p=>new AiBotOption(p.GetProperty("id").GetString()!,p.GetProperty("difficulty").GetInt32())).ToArray();
        AiPersonality Personality(string wanted)
        {
            var chosen = ai.GetProperty("personalities").EnumerateArray()
                .FirstOrDefault(p => string.Equals(p.GetProperty("id").GetString(),wanted,StringComparison.OrdinalIgnoreCase));
            if (chosen.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Unknown AI personality: "+wanted);
            // The source .rai names are the install's own text (Арагорн, Мэггот); only the fallback personality is ours.
            string id = chosen.GetProperty("id").GetString()!;
            return new(id,id == "Default" ? GameText.T("ai.default") : chosen.GetProperty("display_name").GetString()!,
                chosen.GetProperty("difficulty").GetInt32(),chosen.GetProperty("aggressiveness").GetInt32(),chosen.GetProperty("tactics").GetInt32(),
                chosen.GetProperty("scouting").GetInt32(),chosen.GetProperty("harassment").GetInt32(),
                chosen.GetProperty("uses_special_abilities").GetBoolean(),chosen.GetProperty("uses_heroes").GetBoolean());
        }
        _botOf = team => new(team,Personality(fallback));
        // A mission's script sets its opponent's manner itself (AIProfileSet...); the campaign's difficulty shifts how well it plays by a step.
        if (_campaign != null) world.MissionOpponent = (team,wanted) =>
        {
            var usual = Personality(fallback); int Of(string key,int otherwise) => wanted?.GetValueOrDefault(key,otherwise) ?? otherwise;
            int aggression = Math.Clamp(Of("AggressivenessAlpha",usual.Aggressiveness),0,100),rest = 100-Math.Max(10,aggression*8/10);
            var ai = new AiPlayer(team,usual with { Difficulty = Math.Clamp(Of("Difficulty",usual.Difficulty)+(world.MissionDifficulty >= 3 ? 2 : world.MissionDifficulty-1),0,2),Aggressiveness = aggression,Tactics = Of("TacticsAlpha",usual.Tactics),
                Scouting = Of("ScoutingAlpha",usual.Scouting),Harassment = Of("HarassmentAlpha",usual.Harassment),UsesSpecialAbilities = Of("UsesBattleGear",usual.UsesSpecialAbilities ? 1 : 0) != 0,UsesHeroes = Of("UsesHeroes",usual.UsesHeroes ? 1 : 0) != 0 },
                wanted?.ContainsKey("AggressivenessAlpha") == true ? new AiStyle(100-rest,rest/2,rest-rest/2) : null);
            if (Of("Expansion",1) == 0) ai.Profile = ai.Profile with { MaxCitadels = 1 };
            return ai;
        };
        if (_campaign != null && !Godot.OS.GetCmdlineUserArgs().Any(a => a is "--mission-bot" or "--mission-marshal")) return; // the mission's script commands them
        foreach (int team in _campaign != null ? [PlayerTeam] : world.Contenders.Where(t => !PersonPlays(t)))
        {
            string wanted = _bots.ElementAtOrDefault(team) is { Length: > 0 } bot ? bot : _aiPersonality == "" ? fallback : _aiPersonality;
            var choice = AiBotOptions.Resolve(AiRoster.Parse(wanted),botOptions,_matchSeed,team);
            world.AiPlayers.Add(team,new(team,Personality(choice.Id),traits: choice.Traits));
        }
    }

    private string AiSummary() => _world?.AiPlayers.Values.ToArray() is not { Length: > 0 } bots ? "Enemy AI off"
        : bots.Length == 1 ? $"Enemy AI · {AiRoster.Entry(bots[0].Personality.Id).Name}{TraitSuffix(bots[0])} · {AiRoster.Summary(bots[0].Personality.Difficulty,bots[0].Profile.Style)} · {bots[0].Status}"
        : string.Join('\n',bots.Select(ai => $"Player {ai.Team+1} AI · {AiRoster.Entry(ai.Personality.Id).Name}{TraitSuffix(ai)} · {ai.Status}"));

    private static string TraitSuffix(AiPlayer ai) => ai.Traits.Length == 0 ? "" : $" ({AiRoster.TraitList(ai.Traits)})";
}
