using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class DeterministicMappingEngine : IMappingEngine
{
    private static readonly GamepadButtons[] SingleButtons =
    [
        GamepadButtons.DPadUp,
        GamepadButtons.DPadDown,
        GamepadButtons.DPadLeft,
        GamepadButtons.DPadRight,
        GamepadButtons.Start,
        GamepadButtons.Back,
        GamepadButtons.LeftThumb,
        GamepadButtons.RightThumb,
        GamepadButtons.LeftShoulder,
        GamepadButtons.RightShoulder,
        GamepadButtons.A,
        GamepadButtons.B,
        GamepadButtons.X,
        GamepadButtons.Y
    ];

    public GamepadState Apply(GamepadState input, MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var mappedButtons = ApplyButtons(input.Buttons, profile.ButtonRules);
        var mappedTriggers = ApplyTriggers(input.Triggers, profile.TriggerRules);

        return new GamepadState(mappedButtons, mappedTriggers, input.Thumbsticks);
    }

    private static GamepadButtons ApplyButtons(
        GamepadButtons inputButtons,
        IReadOnlyList<ButtonMappingRule> rules)
    {
        if (rules.Count == 0 || inputButtons == GamepadButtons.None)
        {
            return inputButtons;
        }

        var output = GamepadButtons.None;

        foreach (var flag in SingleButtons)
        {
            if ((inputButtons & flag) == 0)
            {
                continue;
            }

            var matchedAny = false;

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (rule.Source != flag)
                {
                    continue;
                }

                output |= rule.Target;
                matchedAny = true;
            }

            if (!matchedAny)
            {
                output |= flag;
            }
        }

        return output;
    }

    private static TriggerState ApplyTriggers(
        TriggerState inputTriggers,
        IReadOnlyList<TriggerMappingRule> rules)
    {
        if (rules.Count == 0)
        {
            return inputTriggers;
        }

        byte left = inputTriggers.Left;
        byte right = inputTriggers.Right;
        var leftOverridden = false;
        var rightOverridden = false;
        byte mappedLeft = 0;
        byte mappedRight = 0;

        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            var sourceValue = rule.Source == TriggerSource.Left
                ? inputTriggers.Left
                : inputTriggers.Right;
            var resolvedValue = sourceValue >= rule.ActivationThreshold ? sourceValue : (byte)0;

            if (rule.Target == TriggerTarget.Left)
            {
                mappedLeft = Math.Max(mappedLeft, resolvedValue);
                leftOverridden = true;
            }
            else
            {
                mappedRight = Math.Max(mappedRight, resolvedValue);
                rightOverridden = true;
            }
        }

        return new TriggerState(
            leftOverridden ? mappedLeft : left,
            rightOverridden ? mappedRight : right);
    }
}
