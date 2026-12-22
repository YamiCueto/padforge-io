using PadForge.Domain;

namespace PadForge.Application.Services;

public static class ProfileValidator
{
    public static ProfileValidationResult Validate(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var errors = new List<string>();
        var conflicts = new List<MappingConflict>();

        if (string.IsNullOrWhiteSpace(profile.ProfileId))
        {
            errors.Add("El identificador del perfil es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            errors.Add("El nombre del perfil es obligatorio.");
        }

        var buttonTargets = new Dictionary<GamepadButtons, List<GamepadButtons>>();
        foreach (var rule in profile.ButtonRules)
        {
            if (rule.Source == GamepadButtons.None || rule.Target == GamepadButtons.None)
            {
                errors.Add("Las reglas de botones no pueden usar valores vacíos.");
                continue;
            }

            if (!buttonTargets.TryGetValue(rule.Target, out var sources))
            {
                sources = [];
                buttonTargets[rule.Target] = sources;
            }

            if (!sources.Contains(rule.Source))
            {
                sources.Add(rule.Source);
            }
        }

        foreach (var pair in buttonTargets)
        {
            if (pair.Value.Count > 1)
            {
                var names = pair.Value.Select(v => v.ToString()).ToArray();
                conflicts.Add(new MappingConflict(
                    pair.Key.ToString(),
                    names,
                    $"Varios botones ({string.Join(", ", names)}) apuntan al mismo destino: {pair.Key}."));
            }
        }

        var triggerTargets = new Dictionary<TriggerTarget, List<TriggerSource>>();
        foreach (var rule in profile.TriggerRules)
        {
            if (!triggerTargets.TryGetValue(rule.Target, out var sources))
            {
                sources = [];
                triggerTargets[rule.Target] = sources;
            }

            if (!sources.Contains(rule.Source))
            {
                sources.Add(rule.Source);
            }
        }

        foreach (var pair in triggerTargets)
        {
            if (pair.Value.Count > 1)
            {
                var names = pair.Value.Select(v => v.ToString()).ToArray();
                conflicts.Add(new MappingConflict(
                    pair.Key.ToString(),
                    names,
                    $"Varios gatillos ({string.Join(", ", names)}) apuntan al mismo destino: {pair.Key}."));
            }
        }

        return new ProfileValidationResult(errors.Count == 0, errors, conflicts);
    }
}
