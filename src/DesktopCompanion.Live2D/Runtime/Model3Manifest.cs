using System.Text.Json;

namespace DesktopCompanion.Live2D.Runtime;

public sealed record Model3MotionReference(
    string FilePath,
    float? FadeInTime,
    float? FadeOutTime);

public sealed record Model3ExpressionReference(
    string Name,
    string FilePath);

public sealed record Model3GroupReference(
    string Target,
    string Name,
    IReadOnlyList<string> Ids);

public sealed record Model3HitAreaReference(
    string Name,
    string Id);

/// <summary>
/// Parses a Live2D Cubism .model3.json descriptor and enforces directory containment
/// for referenced .moc3, texture, physics, pose, expression, and motion files.
/// </summary>
public sealed record Model3Manifest(
    int Version,
    string MocFilePath,
    IReadOnlyList<string> TextureFilePaths,
    string? PhysicsFilePath,
    string? PoseFilePath,
    IReadOnlyList<Model3ExpressionReference> Expressions,
    IReadOnlyDictionary<string, IReadOnlyList<Model3MotionReference>> Motions,
    IReadOnlyList<Model3GroupReference> Groups,
    IReadOnlyList<Model3HitAreaReference> HitAreas)
{
    public IReadOnlyList<string> GetGroupParameterIds(string groupName)
    {
        foreach (var group in Groups)
        {
            if (string.Equals(group.Name, groupName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(group.Target, "Parameter", StringComparison.OrdinalIgnoreCase))
            {
                return group.Ids;
            }
        }

        return [];
    }

    public static Model3Manifest LoadFromFile(string model3JsonPath)
    {
        if (string.IsNullOrWhiteSpace(model3JsonPath) || !File.Exists(model3JsonPath))
        {
            throw new FileNotFoundException($"Model manifest was not found: '{model3JsonPath}'.", model3JsonPath);
        }

        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(model3JsonPath))
            ?? throw new InvalidDataException("Could not resolve model directory.");

        using var stream = File.OpenRead(model3JsonPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var version = root.TryGetProperty("Version", out var versionProp) && versionProp.TryGetInt32(out var parsedVersion)
            ? parsedVersion
            : 3;

        if (!root.TryGetProperty("FileReferences", out var fileRefs))
        {
            throw new InvalidDataException("The .model3.json file is missing 'FileReferences'.");
        }

        if (!fileRefs.TryGetProperty("Moc", out var mocProp) || string.IsNullOrWhiteSpace(mocProp.GetString()))
        {
            throw new InvalidDataException("The .model3.json file is missing 'FileReferences.Moc'.");
        }

        var mocPath = ResolveContainedPath(baseDirectory, mocProp.GetString()!);
        if (!File.Exists(mocPath))
        {
            throw new FileNotFoundException($"Referenced .moc3 file was not found: '{mocPath}'.", mocPath);
        }

        var textures = new List<string>();
        if (fileRefs.TryGetProperty("Textures", out var texturesProp) && texturesProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var tex in texturesProp.EnumerateArray())
            {
                var rel = tex.GetString();
                if (!string.IsNullOrWhiteSpace(rel))
                {
                    textures.Add(ResolveContainedPath(baseDirectory, rel));
                }
            }
        }

        string? physicsPath = null;
        if (fileRefs.TryGetProperty("Physics", out var physicsProp) && !string.IsNullOrWhiteSpace(physicsProp.GetString()))
        {
            physicsPath = ResolveContainedPath(baseDirectory, physicsProp.GetString()!);
        }

        string? posePath = null;
        if (fileRefs.TryGetProperty("Pose", out var poseProp) && !string.IsNullOrWhiteSpace(poseProp.GetString()))
        {
            posePath = ResolveContainedPath(baseDirectory, poseProp.GetString()!);
        }

        var expressions = ParseExpressions(fileRefs, baseDirectory);
        var motions = ParseMotions(fileRefs, baseDirectory);
        var groups = ParseGroups(root);
        var hitAreas = ParseHitAreas(root);

        return new Model3Manifest(
            version,
            mocPath,
            textures,
            physicsPath,
            posePath,
            expressions,
            motions,
            groups,
            hitAreas);
    }

    private static List<Model3ExpressionReference> ParseExpressions(JsonElement fileRefs, string baseDirectory)
    {
        var result = new List<Model3ExpressionReference>();
        if (!fileRefs.TryGetProperty("Expressions", out var expArray) || expArray.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in expArray.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = item.TryGetProperty("Name", out var nameProp) ? nameProp.GetString() : null;
            var relFile = item.TryGetProperty("File", out var fileProp) ? fileProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(relFile))
            {
                continue;
            }

            var resolved = ResolveContainedPath(baseDirectory, relFile);
            if (!File.Exists(resolved))
            {
                continue;
            }

            var fallbackName = Path.GetFileNameWithoutExtension(resolved);
            result.Add(new Model3ExpressionReference(
                string.IsNullOrWhiteSpace(name) ? fallbackName : name,
                resolved));
        }

        return result;
    }

    private static Dictionary<string, IReadOnlyList<Model3MotionReference>> ParseMotions(JsonElement fileRefs, string baseDirectory)
    {
        var result = new Dictionary<string, IReadOnlyList<Model3MotionReference>>(StringComparer.OrdinalIgnoreCase);
        if (!fileRefs.TryGetProperty("Motions", out var motionsObj) || motionsObj.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var groupProp in motionsObj.EnumerateObject())
        {
            if (groupProp.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var list = new List<Model3MotionReference>();
            foreach (var entry in groupProp.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var relFile = entry.TryGetProperty("File", out var fileProp) ? fileProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(relFile))
                {
                    continue;
                }

                var resolved = ResolveContainedPath(baseDirectory, relFile);
                if (!File.Exists(resolved))
                {
                    continue;
                }

                float? fadeIn = entry.TryGetProperty("FadeInTime", out var fiProp) && fiProp.TryGetSingle(out var fi)
                    ? fi
                    : null;
                float? fadeOut = entry.TryGetProperty("FadeOutTime", out var foProp) && foProp.TryGetSingle(out var fo)
                    ? fo
                    : null;

                list.Add(new Model3MotionReference(resolved, fadeIn, fadeOut));
            }

            if (list.Count > 0)
            {
                result[groupProp.Name] = list;
            }
        }

        return result;
    }

    private static List<Model3GroupReference> ParseGroups(JsonElement root)
    {
        var result = new List<Model3GroupReference>();
        if (!root.TryGetProperty("Groups", out var groupsArray) || groupsArray.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in groupsArray.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var target = item.TryGetProperty("Target", out var tProp) ? tProp.GetString() ?? string.Empty : string.Empty;
            var name = item.TryGetProperty("Name", out var nProp) ? nProp.GetString() ?? string.Empty : string.Empty;
            var ids = new List<string>();
            if (item.TryGetProperty("Ids", out var idsArray) && idsArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var idItem in idsArray.EnumerateArray())
                {
                    var id = idItem.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ids.Add(id);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(name) && ids.Count > 0)
            {
                result.Add(new Model3GroupReference(target, name, ids));
            }
        }

        return result;
    }

    private static List<Model3HitAreaReference> ParseHitAreas(JsonElement root)
    {
        var result = new List<Model3HitAreaReference>();
        if (!root.TryGetProperty("HitAreas", out var hitArray) || hitArray.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in hitArray.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = item.TryGetProperty("Name", out var nProp) ? nProp.GetString() : null;
            var id = item.TryGetProperty("Id", out var iProp) ? iProp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
            {
                result.Add(new Model3HitAreaReference(name, id));
            }
        }

        return result;
    }

    private static string ResolveContainedPath(string baseDirectory, string relativePath)
    {
        var normalizedBase = Path.GetFullPath(baseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var fullPath = Path.GetFullPath(Path.Combine(normalizedBase, relativePath));
        if (!fullPath.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Model asset path '{relativePath}' resolves outside the character directory.");
        }

        return fullPath;
    }
}
