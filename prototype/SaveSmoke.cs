using Godot;
using Reforged.Simulation;

/// <summary>--save-smoke: orders are given while bots play, the match is saved, plays on, is loaded from the file, and
/// must reach the same state both at the save and two minutes later.</summary>
public partial class Main
{
    private static int _saveStage; private static string _saveLater = "",_savePath = "";
    private const int SaveAt = 5000,LaterAt = SaveAt+2400;
    private void StepSaveSmoke()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--save-smoke") || _world is not { } world) return;
        if (_saveStage == 0)
        {
            var mine = world.ActiveUnits.Where(u => u.Team == PlayerTeam && u.Health > 0).Select(u => u.Id).ToArray();
            if (world.Tick%400 == 40 && world.Tick < SaveAt && mine.Length > 0)
                world.Enqueue(PlayerTeam,mine.Take(2+world.Tick/400%3),OrderKind.AttackMove,world.Units.First(u => u.Team != PlayerTeam).Node);
            if (world.Tick == SaveAt)
            {
                world.Enqueue(PlayerTeam,mine,OrderKind.Stop); // an order given but not yet carried out
                string name = "smoke-"+Guid.NewGuid(); SaveMatch(name); _savePath = Path.Combine(MatchSave.Folder,name+".json");
            }
            if (world.Tick != LaterAt) return;
            _saveLater = world.StateDigest(); _saveStage = 1; LoadMatch(MatchSave.Read(_savePath)); File.Delete(_savePath);
        }
        else if (world.Tick == LaterAt)
        {
            bool same = world.StateDigest() == _saveLater;
            GD.Print($"SAVE_SMOKE orders {world.Commands.Count} later_same {same}"); GetTree().Quit(same ? 0 : 1);
        }
    }
}
