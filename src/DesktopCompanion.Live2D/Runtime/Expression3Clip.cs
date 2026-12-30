using System.Text.Json;

namespace DesktopCompanion.Live2D.Runtime;

public enum ExpressionBlendMode
{
    Add,
    Multiply,
    Overwrite
}

public sealed record ExpressionParameterEntry(
    string Id,
    float Value,
    ExpressionBlendMode BlendMode);

/// <summary>
/// Parses and blends an official Live2D Cubism .exp3.json facial expression file.
/// Supports Add, Multiply, and Overwrite blend modes with smooth fade transitions.
/// </summary>
public sealed class Expression3Clip
{
    public Expression3Clip(
        string name,
        float fadeInTime,
        float fadeOutTime,
        IReadOnlyList<ExpressionParameterEntry> parameters)
    {
        Name = name;
        FadeInTime = Math.Max(0f, fadeInTime);
        FadeOutTime = Math.Max(0f, fadeOutTime);
        Parameters = parameters;
    }

    public string Name { get; }

    public float FadeInTime { get; }

    public float FadeOutTime { get; }

    public IReadOnlyList<ExpressionParameterEntry> Parameters { get; }

    public static Expression3Clip LoadFromFile(string name, string exp3JsonPath)
    {
        using var stream = File.OpenRead(exp3JsonPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var fadeIn = root.TryGetProperty("FadeInTime", out var fiProp) && fiProp.TryGetSingle(out var fi)
            ? fi
            : 0.5f;
        var fadeOut = root.TryGetProperty("FadeOutTime", out var foProp) && foProp.TryGetSingle(out var fo)
            ? fo
            : 0.5f;

        var entries = new List<ExpressionParameterEntry>();
        if (root.TryGetProperty("Parameters", out var paramsProp) && paramsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in paramsProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var id = item.TryGetProperty("Id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var value = item.TryGetProperty("Value", out var valProp) && valProp.TryGetSingle(out var v)
                    ? v
                    : 0f;

                var blendText = item.TryGetProperty("Blend", out var blendProp) ? blendProp.GetString() : null;
                var blend = blendText switch
                {
                    "Multiply" => ExpressionBlendMode.Multiply,
                    "Overwrite" => ExpressionBlendMode.Overwrite,
                    _ => ExpressionBlendMode.Add
                };

                entries.Add(new ExpressionParameterEntry(id, value, blend));
            }
        }

        return new Expression3Clip(name, fadeIn, fadeOut, entries);
    }

    public void Apply(CubismCoreModel model, float weight)
    {
        var w = Math.Clamp(weight, 0f, 1f);
        if (w <= 0.0001f)
        {
            return;
        }

        foreach (var entry in Parameters)
        {
            switch (entry.BlendMode)
            {
                case ExpressionBlendMode.Add:
                    model.TryAddParameterValue(entry.Id, entry.Value, w);
                    break;
                case ExpressionBlendMode.Multiply:
                    model.TryMultiplyParameterValue(entry.Id, entry.Value, w);
                    break;
                case ExpressionBlendMode.Overwrite:
                    model.TrySetParameterValue(entry.Id, entry.Value, w);
                    break;
            }
        }
    }
}

/// <summary>
/// Manages smooth fade-in / fade-out transitions for .exp3.json expressions.
/// </summary>
public sealed class ExpressionPlayer
{
    private readonly IReadOnlyList<Expression3Clip> _clips;
    private int _activeIndex = -1;
    private float _weight;

    public ExpressionPlayer(IReadOnlyList<Expression3Clip> clips)
    {
        _clips = clips;
    }

    public int Count => _clips.Count;

    public string? ActiveExpressionName =>
        _activeIndex >= 0 && _activeIndex < _clips.Count ? _clips[_activeIndex].Name : null;

    public IReadOnlyList<string> GetExpressionNames() =>
        _clips.Select(c => c.Name).ToArray();

    public void SetExpression(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            _activeIndex = -1;
            _weight = 0f;
            return;
        }

        for (var i = 0; i < _clips.Count; i++)
        {
            if (string.Equals(_clips[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (_activeIndex != i)
                {
                    _activeIndex = i;
                    _weight = 0f;
                }

                return;
            }
        }
    }

    public bool TrySetExpressionByKeyword(params string[] keywords)
    {
        if (_clips.Count == 0 || keywords.Length == 0)
        {
            return false;
        }

        foreach (var keyword in keywords)
        {
            for (var i = 0; i < _clips.Count; i++)
            {
                if (_clips[i].Name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    _activeIndex = i;
                    _weight = 0f;
                    return true;
                }
            }
        }

        return false;
    }

    public void CycleNext()
    {
        if (_clips.Count == 0)
        {
            return;
        }

        _activeIndex++;
        if (_activeIndex >= _clips.Count)
        {
            _activeIndex = -1;
        }
        else
        {
            _weight = 0f;
        }
    }

    public void UpdateAndApply(CubismCoreModel model, float deltaSeconds)
    {
        if (_activeIndex < 0 || _activeIndex >= _clips.Count)
        {
            _weight = 0f;
            return;
        }

        var clip = _clips[_activeIndex];
        var fadeDuration = Math.Max(0.1f, clip.FadeInTime);
        _weight = Math.Clamp(_weight + (Math.Max(0f, deltaSeconds) / fadeDuration), 0f, 1f);
        clip.Apply(model, _weight);
    }
}
