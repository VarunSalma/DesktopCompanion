namespace DesktopCompanion.Live2D.Runtime;

/// <summary>
/// Natural automatic eye-blink controller targeting parameter IDs declared in
/// .model3.json Groups.EyeBlink (or standard ParamEyeLOpen / ParamEyeROpen fallback).
/// </summary>
public sealed class EyeBlinkController
{
    private const float ClosingDuration = 0.08f;
    private const float ClosedDuration = 0.06f;
    private const float OpeningDuration = 0.12f;

    private readonly IReadOnlyList<string> _parameterIds;
    private readonly Random _random = new();

    private BlinkState _state = BlinkState.Open;
    private float _elapsed;
    private float _nextInterval;

    public EyeBlinkController(IReadOnlyList<string> parameterIds)
    {
        _parameterIds = parameterIds.Count > 0
            ? parameterIds
            : ["ParamEyeLOpen", "ParamEyeROpen"];
        _nextInterval = NextRandomInterval();
    }

    public void UpdateAndApply(CubismCoreModel model, float deltaSeconds)
    {
        _elapsed += Math.Max(0f, deltaSeconds);

        float eyeOpenMultiplier = 1f;
        switch (_state)
        {
            case BlinkState.Open:
                if (_elapsed >= _nextInterval)
                {
                    _state = BlinkState.Closing;
                    _elapsed = 0f;
                }
                break;

            case BlinkState.Closing:
                eyeOpenMultiplier = 1f - Math.Clamp(_elapsed / ClosingDuration, 0f, 1f);
                if (_elapsed >= ClosingDuration)
                {
                    _state = BlinkState.Closed;
                    _elapsed = 0f;
                }
                break;

            case BlinkState.Closed:
                eyeOpenMultiplier = 0f;
                if (_elapsed >= ClosedDuration)
                {
                    _state = BlinkState.Opening;
                    _elapsed = 0f;
                }
                break;

            case BlinkState.Opening:
                eyeOpenMultiplier = Math.Clamp(_elapsed / OpeningDuration, 0f, 1f);
                if (_elapsed >= OpeningDuration)
                {
                    _state = BlinkState.Open;
                    _elapsed = 0f;
                    _nextInterval = NextRandomInterval();
                }
                break;
        }

        if (eyeOpenMultiplier < 0.999f)
        {
            foreach (var paramId in _parameterIds)
            {
                model.TryMultiplyParameterValue(paramId, eyeOpenMultiplier);
            }
        }
    }

    private float NextRandomInterval() => 2.2f + ((float)_random.NextDouble() * 3.8f);

    private enum BlinkState
    {
        Open,
        Closing,
        Closed,
        Opening
    }
}
