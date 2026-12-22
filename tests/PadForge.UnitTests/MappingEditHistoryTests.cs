using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class MappingEditHistoryTests
{
    [Fact]
    public void UndoAndRedo_RestoresSequentialMappingEdits()
    {
        var initial = MappingProfile.Identity("p1", "Perfil", "loc:USB(2)");
        var step1 = initial with { ButtonRules = [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)] };
        var step2 = step1 with { ButtonRules = [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.Y)] };

        var history = new MappingEditHistory(initial);
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);

        history.Commit(step1);
        history.Commit(step2);

        Assert.True(history.CanUndo);
        Assert.Equal(GamepadButtons.Y, history.Current.ButtonRules[0].Target);

        var afterUndo1 = history.Undo();
        Assert.Equal(GamepadButtons.B, afterUndo1.ButtonRules[0].Target);
        Assert.True(history.CanRedo);

        var afterUndo2 = history.Undo();
        Assert.Empty(afterUndo2.ButtonRules);
        Assert.False(history.CanUndo);

        var afterRedo = history.Redo();
        Assert.Equal(GamepadButtons.B, afterRedo.ButtonRules[0].Target);
    }
}
