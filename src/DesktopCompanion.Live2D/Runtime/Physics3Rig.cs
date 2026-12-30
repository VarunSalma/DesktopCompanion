using System.Numerics;
using System.Text.Json;

namespace DesktopCompanion.Live2D.Runtime;

/// <summary>
/// Lightweight pendulum physics solver driven by official Live2D Cubism .physics3.json definitions.
/// Supports normalized Position/Angle inputs, multi-vertex pendulum chains, mobility/delay/acceleration/radius,
/// effective gravity/wind forces, and blended Angle/X/Y outputs.
/// </summary>
public sealed class Physics3Rig
{
    private const float FixedStepSeconds = 1f / 60f;
    private const int MaxSubstepsPerFrame = 4;

    private readonly Vector2 _gravity;
    private readonly Vector2 _wind;
    private readonly List<PhysicsSettingState> _settings;
    private Vector2 _externalImpulse;
    private float _accumulator;

    private Physics3Rig(Vector2 gravity, Vector2 wind, List<PhysicsSettingState> settings)
    {
        _gravity = gravity;
        _wind = wind;
        _settings = settings;
    }

    public int SettingCount => _settings.Count;

    public void ApplyExternalImpulse(Vector2 impulse)
    {
        _externalImpulse = Vector2.Clamp(
            _externalImpulse + impulse,
            new Vector2(-12f, -12f),
            new Vector2(12f, 12f));
    }

    public static Physics3Rig LoadFromFile(string physics3JsonPath)
    {
        using var stream = File.OpenRead(physics3JsonPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var gravity = new Vector2(0f, -1f);
        var wind = Vector2.Zero;

        if (root.TryGetProperty("Meta", out var meta) &&
            meta.TryGetProperty("EffectiveForces", out var forces) &&
            forces.ValueKind == JsonValueKind.Object)
        {
            if (forces.TryGetProperty("Gravity", out var g))
            {
                gravity = ReadVector2(g, gravity);
            }

            if (forces.TryGetProperty("Wind", out var w))
            {
                wind = ReadVector2(w, wind);
            }
        }

        var settings = new List<PhysicsSettingState>();
        if (root.TryGetProperty("PhysicsSettings", out var settingsArray) &&
            settingsArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var settingEl in settingsArray.EnumerateArray())
            {
                var parsed = ParseSetting(settingEl);
                if (parsed is not null)
                {
                    settings.Add(parsed);
                }
            }
        }

        return new Physics3Rig(gravity, wind, settings);
    }

    public void Evaluate(CubismCoreModel model, float deltaSeconds)
    {
        var clampedDelta = Math.Clamp(deltaSeconds, 0f, 0.05f);
        _accumulator += clampedDelta;

        var steps = 0;
        while (_accumulator >= FixedStepSeconds && steps < MaxSubstepsPerFrame)
        {
            StepPhysics(model, FixedStepSeconds);
            _accumulator -= FixedStepSeconds;
            steps++;
        }

        if (steps == 0 && clampedDelta > 0f)
        {
            ApplyOutputs(model);
        }
    }

    private void StepPhysics(CubismCoreModel model, float dt)
    {
        foreach (var setting in _settings)
        {
            var totalTranslation = Vector2.Zero;
            var totalAngleDeg = 0f;

            foreach (var input in setting.Inputs)
            {
                if (!model.TryGetParameterBounds(input.ParameterId, out var min, out var max, out var def) ||
                    !model.TryGetParameterValue(input.ParameterId, out var current))
                {
                    continue;
                }

                var range = input.Type == PhysicsAxisType.Angle
                    ? setting.AngleNorm
                    : setting.PositionNorm;

                var normalized = NormalizeValue(current, min, max, def, range, input.Reflect);
                var weightFactor = input.Weight * 0.01f;

                switch (input.Type)
                {
                    case PhysicsAxisType.X:
                        totalTranslation.X += normalized * weightFactor;
                        break;
                    case PhysicsAxisType.Y:
                        totalTranslation.Y += normalized * weightFactor;
                        break;
                    case PhysicsAxisType.Angle:
                        totalAngleDeg += normalized * weightFactor;
                        break;
                }
            }

            var radAngle = totalAngleDeg * (MathF.PI / 180f);
            var totalGravity = RotateVector(
                _gravity.LengthSquared() < 0.0001f ? new Vector2(0f, -1f) : Vector2.Normalize(_gravity),
                radAngle);

            var particles = setting.Particles;
            if (particles.Count < 2)
            {
                continue;
            }

            var rotatedTranslation = RotateVector(totalTranslation, -radAngle);
            particles[0].Position = rotatedTranslation;
            particles[0].LastPosition = rotatedTranslation;

            for (var i = 1; i < particles.Count; i++)
            {
                var prev = particles[i - 1];
                var curr = particles[i];

                var accel = Math.Max(0.1f, curr.Acceleration);
                var delay = Math.Clamp(curr.Delay * dt * 30f, 0.02f, 0.95f);
                var radius = Math.Max(0.001f, curr.Radius);

                // Rotate the segment direction slightly toward the new gravity vector for natural lag.
                var prevDir = curr.Position - prev.Position;
                if (prevDir.LengthSquared() < 0.00001f)
                {
                    prevDir = totalGravity * radius;
                }

                var gravityDelta = DirectionToRadian(curr.LastGravity, totalGravity);
                var rotatedDir = RotateVector(prevDir, gravityDelta / Math.Max(1f, accel));

                curr.LastPosition = curr.Position;
                var predicted = prev.Position + rotatedDir;

                // Apply damped displacement velocity + gentle gravity/wind/drag impulse pull (consistent units, no 1/dt blowup).
                var force = (totalGravity * (accel * 0.05f)) + ((_wind + _externalImpulse) * 0.05f);
                var candidate = predicted + (curr.Velocity * delay) + (force * (delay * delay));

                var delta = candidate - prev.Position;
                var dist = delta.Length();
                var constrained = dist > 0.00001f
                    ? prev.Position + ((delta / dist) * radius)
                    : prev.Position + (totalGravity * radius);

                // Mobility damps velocity smoothly; capped at 0.94 so dresses/hair settle gently without vibrating.
                var damping = Math.Clamp(curr.Mobility, 0f, 0.94f);
                var stepVelocity = constrained - curr.LastPosition;
                var maxSpeed = radius * 0.35f;
                if (stepVelocity.LengthSquared() > maxSpeed * maxSpeed)
                {
                    stepVelocity = Vector2.Normalize(stepVelocity) * maxSpeed;
                }

                curr.Velocity = stepVelocity * damping;
                curr.Position = constrained;
                curr.LastGravity = totalGravity;
            }
        }

        _externalImpulse *= 0.86f;
        if (_externalImpulse.LengthSquared() < 0.0001f)
        {
            _externalImpulse = Vector2.Zero;
        }

        ApplyOutputs(model);
    }

    private void ApplyOutputs(CubismCoreModel model)
    {
        var restDown = _gravity.LengthSquared() < 0.0001f ? new Vector2(0f, -1f) : Vector2.Normalize(_gravity);

        foreach (var setting in _settings)
        {
            var particles = setting.Particles;
            if (particles.Count < 2)
            {
                continue;
            }

            foreach (var output in setting.Outputs)
            {
                var idx = Math.Clamp(output.VertexIndex, 1, particles.Count - 1);
                var parent = particles[idx - 1].Position;
                var child = particles[idx].Position;
                var segVec = child - parent;

                // Official Live2D .physics3.json angle scales expect radians, not degrees.
                float rawOutput = output.Type switch
                {
                    PhysicsAxisType.X => segVec.X,
                    PhysicsAxisType.Y => segVec.Y,
                    PhysicsAxisType.Angle => DirectionToRadian(restDown, segVec),
                    _ => 0f
                };

                if (output.Reflect)
                {
                    rawOutput = -rawOutput;
                }

                var scaled = rawOutput * output.Scale;
                var weight = Math.Clamp(output.Weight * 0.01f, 0f, 1f);
                model.TrySetParameterValue(output.ParameterId, scaled, weight);
            }
        }
    }

    private static float DirectionToRadian(Vector2 from, Vector2 to)
    {
        if (from.LengthSquared() < 0.00001f || to.LengthSquared() < 0.00001f)
        {
            return 0f;
        }

        var cross = (from.X * to.Y) - (from.Y * to.X);
        var dot = (from.X * to.X) + (from.Y * to.Y);
        return MathF.Atan2(cross, dot);
    }

    private static Vector2 RotateVector(Vector2 v, float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        return new Vector2((v.X * cos) - (v.Y * sin), (v.X * sin) + (v.Y * cos));
    }

    private static float NormalizeValue(
        float value,
        float min,
        float max,
        float def,
        PhysicsNormalization norm,
        bool reflect)
    {
        var result = 0f;
        var paramVal = Math.Clamp(value, min, max);
        var normMax = norm.Maximum;
        var normMin = norm.Minimum;
        var normDef = norm.Default;

        if (paramVal >= def)
        {
            var span = max - def;
            if (span > 0.0001f)
            {
                result = normDef + ((normMax - normDef) * ((paramVal - def) / span));
            }
        }
        else
        {
            var span = def - min;
            if (span > 0.0001f)
            {
                result = normDef + ((normMin - normDef) * ((def - paramVal) / span));
            }
        }

        return reflect ? -result : result;
    }

    private static PhysicsSettingState? ParseSetting(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var inputs = new List<PhysicsInput>();
        if (el.TryGetProperty("Input", out var inArr) && inArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in inArr.EnumerateArray())
            {
                if (!item.TryGetProperty("Source", out var src) ||
                    !src.TryGetProperty("Id", out var idProp) ||
                    string.IsNullOrWhiteSpace(idProp.GetString()))
                {
                    continue;
                }

                inputs.Add(new PhysicsInput(
                    idProp.GetString()!,
                    item.TryGetProperty("Weight", out var w) && w.TryGetSingle(out var wv) ? wv : 100f,
                    ParseAxisType(item.TryGetProperty("Type", out var t) ? t.GetString() : null),
                    item.TryGetProperty("Reflect", out var r) && r.ValueKind == JsonValueKind.True));
            }
        }

        var outputs = new List<PhysicsOutput>();
        if (el.TryGetProperty("Output", out var outArr) && outArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in outArr.EnumerateArray())
            {
                if (!item.TryGetProperty("Destination", out var dst) ||
                    !dst.TryGetProperty("Id", out var idProp) ||
                    string.IsNullOrWhiteSpace(idProp.GetString()))
                {
                    continue;
                }

                outputs.Add(new PhysicsOutput(
                    idProp.GetString()!,
                    item.TryGetProperty("VertexIndex", out var vi) && vi.TryGetInt32(out var viv) ? viv : 1,
                    item.TryGetProperty("Scale", out var sc) && sc.TryGetSingle(out var scv) ? scv : 1f,
                    item.TryGetProperty("Weight", out var w) && w.TryGetSingle(out var wv) ? wv : 100f,
                    ParseAxisType(item.TryGetProperty("Type", out var t) ? t.GetString() : null),
                    item.TryGetProperty("Reflect", out var r) && r.ValueKind == JsonValueKind.True));
            }
        }

        var particles = new List<PhysicsParticle>();
        if (el.TryGetProperty("Vertices", out var vertArr) && vertArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in vertArr.EnumerateArray())
            {
                var pos = item.TryGetProperty("Position", out var posEl)
                    ? ReadVector2(posEl, Vector2.Zero)
                    : Vector2.Zero;
                var mobility = item.TryGetProperty("Mobility", out var m) && m.TryGetSingle(out var mv) ? mv : 0.95f;
                var delay = item.TryGetProperty("Delay", out var d) && d.TryGetSingle(out var dv) ? dv : 0.8f;
                var accel = item.TryGetProperty("Acceleration", out var a) && a.TryGetSingle(out var av) ? av : 1.0f;
                var radius = item.TryGetProperty("Radius", out var rad) && rad.TryGetSingle(out var rv) ? rv : 0.0f;
                particles.Add(new PhysicsParticle(pos, mobility, delay, accel, radius));
            }
        }

        if (inputs.Count == 0 || outputs.Count == 0 || particles.Count < 2)
        {
            return null;
        }

        var posNorm = new PhysicsNormalization(-10f, 0f, 10f);
        var angleNorm = new PhysicsNormalization(-10f, 0f, 10f);
        if (el.TryGetProperty("Normalization", out var normEl) && normEl.ValueKind == JsonValueKind.Object)
        {
            if (normEl.TryGetProperty("Position", out var pn))
            {
                posNorm = ReadNormalization(pn, posNorm);
            }

            if (normEl.TryGetProperty("Angle", out var an))
            {
                angleNorm = ReadNormalization(an, angleNorm);
            }
        }

        return new PhysicsSettingState(inputs, outputs, particles, posNorm, angleNorm);
    }

    private static PhysicsAxisType ParseAxisType(string? value) => value switch
    {
        "X" => PhysicsAxisType.X,
        "Y" => PhysicsAxisType.Y,
        _ => PhysicsAxisType.Angle
    };

    private static Vector2 ReadVector2(JsonElement el, Vector2 fallback)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        var x = el.TryGetProperty("X", out var xProp) && xProp.TryGetSingle(out var xv) ? xv : fallback.X;
        var y = el.TryGetProperty("Y", out var yProp) && yProp.TryGetSingle(out var yv) ? yv : fallback.Y;
        return new Vector2(x, y);
    }

    private static PhysicsNormalization ReadNormalization(JsonElement el, PhysicsNormalization fallback)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        var min = el.TryGetProperty("Minimum", out var minP) && minP.TryGetSingle(out var minV) ? minV : fallback.Minimum;
        var def = el.TryGetProperty("Default", out var defP) && defP.TryGetSingle(out var defV) ? defV : fallback.Default;
        var max = el.TryGetProperty("Maximum", out var maxP) && maxP.TryGetSingle(out var maxV) ? maxV : fallback.Maximum;
        return new PhysicsNormalization(min, def, max);
    }

    private enum PhysicsAxisType
    {
        X,
        Y,
        Angle
    }

    private sealed record PhysicsNormalization(float Minimum, float Default, float Maximum);

    private sealed record PhysicsInput(string ParameterId, float Weight, PhysicsAxisType Type, bool Reflect);

    private sealed record PhysicsOutput(string ParameterId, int VertexIndex, float Scale, float Weight, PhysicsAxisType Type, bool Reflect);

    private sealed class PhysicsParticle
    {
        public PhysicsParticle(Vector2 position, float mobility, float delay, float acceleration, float radius)
        {
            Position = position;
            LastPosition = position;
            LastGravity = new Vector2(0f, -1f);
            Mobility = Math.Clamp(mobility, 0f, 1f);
            Delay = Math.Max(0f, delay);
            Acceleration = acceleration;
            Radius = Math.Max(0f, radius);
        }

        public Vector2 Position { get; set; }

        public Vector2 LastPosition { get; set; }

        public Vector2 LastGravity { get; set; }

        public Vector2 Velocity { get; set; }

        public float Mobility { get; }

        public float Delay { get; }

        public float Acceleration { get; }

        public float Radius { get; }
    }

    private sealed class PhysicsSettingState
    {
        public PhysicsSettingState(
            List<PhysicsInput> inputs,
            List<PhysicsOutput> outputs,
            List<PhysicsParticle> particles,
            PhysicsNormalization positionNorm,
            PhysicsNormalization angleNorm)
        {
            Inputs = inputs;
            Outputs = outputs;
            Particles = particles;
            PositionNorm = positionNorm;
            AngleNorm = angleNorm;
        }

        public List<PhysicsInput> Inputs { get; }

        public List<PhysicsOutput> Outputs { get; }

        public List<PhysicsParticle> Particles { get; }

        public PhysicsNormalization PositionNorm { get; }

        public PhysicsNormalization AngleNorm { get; }
    }
}
