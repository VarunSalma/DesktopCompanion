using System.Text.Json;

namespace DesktopCompanion.Live2D.Runtime;

public enum MotionCurveTarget
{
    Model,
    Parameter,
    PartOpacity
}

public enum MotionSegmentType
{
    Linear = 0,
    Bezier = 1,
    Stepped = 2,
    InverseStepped = 3
}

public sealed record MotionKeyPoint(float Time, float Value);

public sealed record MotionSegment(
    MotionSegmentType Type,
    MotionKeyPoint Start,
    MotionKeyPoint End,
    MotionKeyPoint? Control1 = null,
    MotionKeyPoint? Control2 = null);

public sealed record MotionCurve(
    MotionCurveTarget Target,
    string Id,
    float? FadeInTime,
    float? FadeOutTime,
    IReadOnlyList<MotionSegment> Segments)
{
    public float Evaluate(float time)
    {
        if (Segments.Count == 0)
        {
            return 0f;
        }

        if (time <= Segments[0].Start.Time)
        {
            return Segments[0].Start.Value;
        }

        for (var i = 0; i < Segments.Count; i++)
        {
            var seg = Segments[i];
            if (time <= seg.End.Time)
            {
                return EvaluateSegment(seg, time);
            }
        }

        return Segments[^1].End.Value;
    }

    private static float EvaluateSegment(MotionSegment seg, float time)
    {
        var duration = seg.End.Time - seg.Start.Time;
        if (duration <= 0.00001f)
        {
            return seg.End.Value;
        }

        var t = Math.Clamp((time - seg.Start.Time) / duration, 0f, 1f);

        return seg.Type switch
        {
            MotionSegmentType.Linear => Lerp(seg.Start.Value, seg.End.Value, t),
            MotionSegmentType.Bezier => EvaluateCubicBezier(
                seg.Start,
                seg.Control1 ?? seg.Start,
                seg.Control2 ?? seg.End,
                seg.End,
                t),
            MotionSegmentType.Stepped => seg.Start.Value,
            MotionSegmentType.InverseStepped => seg.End.Value,
            _ => Lerp(seg.Start.Value, seg.End.Value, t)
        };
    }

    private static float EvaluateCubicBezier(
        MotionKeyPoint p0,
        MotionKeyPoint p1,
        MotionKeyPoint p2,
        MotionKeyPoint p3,
        float t)
    {
        var oneMinusT = 1f - t;
        var a = oneMinusT * oneMinusT * oneMinusT;
        var b = 3f * oneMinusT * oneMinusT * t;
        var c = 3f * oneMinusT * t * t;
        var d = t * t * t;
        return (a * p0.Value) + (b * p1.Value) + (c * p2.Value) + (d * p3.Value);
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);
}

/// <summary>
/// Parses and evaluates an official Live2D Cubism .motion3.json clip.
/// Supports Linear (0), Bezier (1), Stepped (2), and InverseStepped (3) curve segments.
/// </summary>
public sealed class Motion3Clip
{
    private Motion3Clip(
        string name,
        float duration,
        float fps,
        bool loop,
        float fadeInTime,
        float fadeOutTime,
        IReadOnlyList<MotionCurve> curves)
    {
        Name = name;
        Duration = Math.Max(0f, duration);
        Fps = fps <= 0f ? 30f : fps;
        Loop = loop;
        FadeInTime = Math.Max(0f, fadeInTime);
        FadeOutTime = Math.Max(0f, fadeOutTime);
        Curves = curves;
    }

    public string Name { get; }

    public float Duration { get; }

    public float Fps { get; }

    public bool Loop { get; }

    public float FadeInTime { get; }

    public float FadeOutTime { get; }

    public IReadOnlyList<MotionCurve> Curves { get; }

    public static Motion3Clip LoadFromFile(
        string motion3JsonPath,
        float? overrideFadeIn = null,
        float? overrideFadeOut = null,
        bool? overrideLoop = null)
    {
        using var stream = File.OpenRead(motion3JsonPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var duration = 0f;
        var fps = 30f;
        var loop = false;
        var fadeIn = 0.5f;
        var fadeOut = 0.5f;

        if (root.TryGetProperty("Meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("Duration", out var durProp) && durProp.TryGetSingle(out var d))
            {
                duration = d;
            }

            if (meta.TryGetProperty("Fps", out var fpsProp) && fpsProp.TryGetSingle(out var f))
            {
                fps = f;
            }

            if (meta.TryGetProperty("Loop", out var loopProp) &&
                (loopProp.ValueKind is JsonValueKind.True or JsonValueKind.False))
            {
                loop = loopProp.GetBoolean();
            }

            if (meta.TryGetProperty("FadeInTime", out var fiProp) && fiProp.TryGetSingle(out var fi))
            {
                fadeIn = fi;
            }

            if (meta.TryGetProperty("FadeOutTime", out var foProp) && foProp.TryGetSingle(out var fo))
            {
                fadeOut = fo;
            }
        }

        if (overrideFadeIn.HasValue)
        {
            fadeIn = overrideFadeIn.Value;
        }

        if (overrideFadeOut.HasValue)
        {
            fadeOut = overrideFadeOut.Value;
        }

        if (overrideLoop.HasValue)
        {
            loop = overrideLoop.Value;
        }

        var curves = new List<MotionCurve>();
        if (root.TryGetProperty("Curves", out var curvesProp) && curvesProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var curveEl in curvesProp.EnumerateArray())
            {
                var parsed = ParseCurve(curveEl);
                if (parsed is not null)
                {
                    curves.Add(parsed);
                }
            }
        }

        return new Motion3Clip(
            Path.GetFileNameWithoutExtension(motion3JsonPath),
            duration,
            fps,
            loop,
            fadeIn,
            fadeOut,
            curves);
    }

    public void Apply(CubismCoreModel model, float time, float globalWeight)
    {
        if (globalWeight <= 0.0001f || Curves.Count == 0)
        {
            return;
        }

        var evalTime = Loop && Duration > 0.0001f
            ? time % Duration
            : Math.Clamp(time, 0f, Duration);

        var baseWeight = ComputeEnvelopeWeight(evalTime, FadeInTime, FadeOutTime, Loop, Duration) * globalWeight;

        foreach (var curve in Curves)
        {
            var curveWeight = curve.FadeInTime.HasValue || curve.FadeOutTime.HasValue
                ? ComputeEnvelopeWeight(
                    evalTime,
                    curve.FadeInTime ?? FadeInTime,
                    curve.FadeOutTime ?? FadeOutTime,
                    Loop,
                    Duration) * globalWeight
                : baseWeight;

            if (curveWeight <= 0.0001f)
            {
                continue;
            }

            var value = curve.Evaluate(evalTime);
            switch (curve.Target)
            {
                case MotionCurveTarget.Parameter:
                    model.TrySetParameterValue(curve.Id, value, curveWeight);
                    break;
                case MotionCurveTarget.PartOpacity:
                    model.TrySetPartOpacity(curve.Id, value);
                    break;
            }
        }
    }

    private static float ComputeEnvelopeWeight(float time, float fadeIn, float fadeOut, bool loop, float duration)
    {
        if (loop)
        {
            return 1f;
        }

        var weight = 1f;
        if (fadeIn > 0.0001f && time < fadeIn)
        {
            weight = Math.Min(weight, Math.Clamp(time / fadeIn, 0f, 1f));
        }

        if (fadeOut > 0.0001f && duration > 0.0001f)
        {
            var remaining = duration - time;
            if (remaining < fadeOut)
            {
                weight = Math.Min(weight, Math.Clamp(remaining / fadeOut, 0f, 1f));
            }
        }

        return weight;
    }

    private static MotionCurve? ParseCurve(JsonElement curveEl)
    {
        if (curveEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var targetText = curveEl.TryGetProperty("Target", out var tProp) ? tProp.GetString() : null;
        var id = curveEl.TryGetProperty("Id", out var idProp) ? idProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(targetText) || string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var target = targetText switch
        {
            "Parameter" => MotionCurveTarget.Parameter,
            "PartOpacity" => MotionCurveTarget.PartOpacity,
            "Model" => MotionCurveTarget.Model,
            _ => MotionCurveTarget.Parameter
        };

        float? fadeIn = curveEl.TryGetProperty("FadeInTime", out var fiProp) && fiProp.TryGetSingle(out var fi)
            ? fi
            : null;
        float? fadeOut = curveEl.TryGetProperty("FadeOutTime", out var foProp) && foProp.TryGetSingle(out var fo)
            ? fo
            : null;

        var segments = new List<MotionSegment>();
        if (curveEl.TryGetProperty("Segments", out var segProp) && segProp.ValueKind == JsonValueKind.Array)
        {
            var raw = new List<float>();
            foreach (var v in segProp.EnumerateArray())
            {
                if (v.TryGetSingle(out var f))
                {
                    raw.Add(f);
                }
            }

            if (raw.Count >= 2)
            {
                var start = new MotionKeyPoint(raw[0], raw[1]);
                var idx = 2;
                while (idx < raw.Count)
                {
                    var segType = (MotionSegmentType)(int)raw[idx++];
                    if (segType == MotionSegmentType.Bezier)
                    {
                        if (idx + 5 >= raw.Count)
                        {
                            break;
                        }

                        var c1 = new MotionKeyPoint(raw[idx], raw[idx + 1]);
                        var c2 = new MotionKeyPoint(raw[idx + 2], raw[idx + 3]);
                        var end = new MotionKeyPoint(raw[idx + 4], raw[idx + 5]);
                        idx += 6;
                        segments.Add(new MotionSegment(MotionSegmentType.Bezier, start, end, c1, c2));
                        start = end;
                    }
                    else
                    {
                        if (idx + 1 >= raw.Count)
                        {
                            break;
                        }

                        var end = new MotionKeyPoint(raw[idx], raw[idx + 1]);
                        idx += 2;
                        segments.Add(new MotionSegment(segType, start, end));
                        start = end;
                    }
                }
            }
        }

        return segments.Count == 0
            ? null
            : new MotionCurve(target, id, fadeIn, fadeOut, segments);
    }
}

/// <summary>
/// Plays looping idle motions, hit-area-specific action groups, and directly selected clips with smooth cross-fading.
/// </summary>
public sealed class MotionPlayer
{
    private readonly List<Motion3Clip> _idleClips;
    private readonly List<Motion3Clip> _actionClips;
    private readonly Dictionary<string, List<Motion3Clip>> _clipsByGroup;
    private readonly List<(string Group, string Name, Motion3Clip Clip)> _catalog;
    private readonly Random _random = new();

    private Motion3Clip? _currentClip;
    private float _currentTime;
    private float _currentWeight;
    private float _currentFadeInDuration;
    private bool _isPlayingAction;

    public MotionPlayer(List<Motion3Clip> idleClips, List<Motion3Clip> actionClips)
        : this(BuildDefaultGroups(idleClips, actionClips))
    {
    }

    public MotionPlayer(IReadOnlyDictionary<string, List<Motion3Clip>> clipsByGroup)
    {
        _idleClips = [];
        _actionClips = [];
        _clipsByGroup = new Dictionary<string, List<Motion3Clip>>(StringComparer.OrdinalIgnoreCase);
        _catalog = [];

        foreach (var (group, clips) in clipsByGroup)
        {
            if (clips.Count == 0)
            {
                continue;
            }

            _clipsByGroup[group] = clips;
            var isIdle = string.Equals(group, "Idle", StringComparison.OrdinalIgnoreCase);
            foreach (var clip in clips)
            {
                if (isIdle)
                {
                    _idleClips.Add(clip);
                }
                else
                {
                    _actionClips.Add(clip);
                }

                _catalog.Add((group, clip.Name, clip));
            }
        }

        if (_idleClips.Count > 0)
        {
            StartClip(_idleClips[0], isAction: false);
        }
    }

    public bool HasAnyMotions => _idleClips.Count > 0 || _actionClips.Count > 0;

    public string? CurrentMotionName => _currentClip?.Name;

    public IReadOnlyList<(string Group, string Name)> GetMotionItems() =>
        _catalog.Select(entry => (entry.Group, entry.Name)).ToArray();

    public void TriggerRandomAction()
    {
        if (_actionClips.Count == 0)
        {
            return;
        }

        var next = _actionClips[_random.Next(_actionClips.Count)];
        StartClip(next, isAction: true);
    }

    public bool TriggerGroupAction(string groupHint)
    {
        if (string.IsNullOrWhiteSpace(groupHint))
        {
            TriggerRandomAction();
            return _actionClips.Count > 0;
        }

        // Exact match first (e.g. "TapHead", "TapBody", "Tap").
        if (_clipsByGroup.TryGetValue(groupHint, out var exactClips) && exactClips.Count > 0)
        {
            StartClip(exactClips[_random.Next(exactClips.Count)], isAction: !string.Equals(groupHint, "Idle", StringComparison.OrdinalIgnoreCase));
            return true;
        }

        // Substring match (e.g. hint "Head" matches "TapHead" or "FlickHead").
        var matched = new List<Motion3Clip>();
        foreach (var (group, clips) in _clipsByGroup)
        {
            if (string.Equals(group, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (group.Contains(groupHint, StringComparison.OrdinalIgnoreCase))
            {
                matched.AddRange(clips);
            }
        }

        if (matched.Count > 0)
        {
            StartClip(matched[_random.Next(matched.Count)], isAction: true);
            return true;
        }

        // General "Tap" group fallback before random action.
        if (_clipsByGroup.TryGetValue("Tap", out var tapClips) && tapClips.Count > 0)
        {
            StartClip(tapClips[_random.Next(tapClips.Count)], isAction: true);
            return true;
        }

        TriggerRandomAction();
        return _actionClips.Count > 0;
    }

    public bool PlayMotion(string group, string name)
    {
        foreach (var entry in _catalog)
        {
            if (string.Equals(entry.Group, group, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                var isAction = !string.Equals(entry.Group, "Idle", StringComparison.OrdinalIgnoreCase);
                StartClip(entry.Clip, isAction);
                return true;
            }
        }

        return false;
    }

    public void UpdateAndApply(CubismCoreModel model, float deltaSeconds)
    {
        var clip = _currentClip;
        if (clip is null)
        {
            if (_idleClips.Count > 0)
            {
                clip = StartClip(_idleClips[_random.Next(_idleClips.Count)], isAction: false);
            }
            else
            {
                return;
            }
        }

        _currentTime += Math.Max(0f, deltaSeconds);
        if (_currentFadeInDuration > 0.0001f)
        {
            _currentWeight = Math.Clamp(_currentWeight + (deltaSeconds / _currentFadeInDuration), 0f, 1f);
        }
        else
        {
            _currentWeight = 1f;
        }

        if (!clip.Loop && _currentTime >= clip.Duration)
        {
            if (_idleClips.Count > 0)
            {
                clip = StartClip(_idleClips[_random.Next(_idleClips.Count)], isAction: false);
            }
            else
            {
                clip.Apply(model, clip.Duration, 1f);
                _currentClip = null;
                _isPlayingAction = false;
                return;
            }
        }
        else if (!_isPlayingAction && clip.Loop && _idleClips.Count > 1 && clip.Duration > 0.1f && _currentTime >= clip.Duration)
        {
            _currentTime %= clip.Duration;
        }

        clip.Apply(model, _currentTime, _currentWeight);
    }

    private Motion3Clip StartClip(Motion3Clip clip, bool isAction)
    {
        _currentClip = clip;
        _currentTime = 0f;
        _currentFadeInDuration = Math.Max(0.1f, clip.FadeInTime);
        _currentWeight = 0f;
        _isPlayingAction = isAction;
        return clip;
    }

    private static Dictionary<string, List<Motion3Clip>> BuildDefaultGroups(
        List<Motion3Clip> idleClips,
        List<Motion3Clip> actionClips)
    {
        var dict = new Dictionary<string, List<Motion3Clip>>(StringComparer.OrdinalIgnoreCase);
        if (idleClips.Count > 0)
        {
            dict["Idle"] = idleClips;
        }

        if (actionClips.Count > 0)
        {
            dict["Tap"] = actionClips;
        }

        return dict;
    }
}
