using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class ActiveCharacterCoordinatorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly CharacterDefinition _freeCharacter;
    private readonly CharacterDefinition _premiumCharacter;

    public ActiveCharacterCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dc-coord-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "model.model3.json"), "{}");

        _freeCharacter = new CharacterDefinition
        {
            Id = "builtin.free-one",
            DisplayName = "Free Character",
            Tier = CharacterTier.Free,
            IsBuiltIn = true,
            RootDirectory = _tempDir,
            ModelEntryFile = "model.model3.json"
        };

        _premiumCharacter = new CharacterDefinition
        {
            Id = "pack.premium-one",
            DisplayName = "Premium Character",
            Tier = CharacterTier.Premium,
            PackId = "pack.premium",
            RootDirectory = _tempDir,
            ModelEntryFile = "model.model3.json"
        };
    }

    [Fact]
    public async Task ActivateCharacterAsync_BlocksPremiumCharacter_WhenNotEntitled()
    {
        var renderer = new SpyRenderer(RendererStatus.Ready);
        var settingsService = new SettingsService(new InMemorySettingsStore());
        await using var coordinator = new ActiveCharacterCoordinator(
            new FakeCatalog(_freeCharacter, _premiumCharacter),
            new AlwaysValidValidator(),
            new DefaultCharacterEntitlementService(),
            renderer,
            settingsService,
            NullLogger<ActiveCharacterCoordinator>.Instance);

        var result = await coordinator.ActivateCharacterAsync(_premiumCharacter.Id);

        Assert.False(result.Succeeded);
        Assert.Null(renderer.ActiveCharacterId);
        Assert.Equal(0, renderer.LoadCount);
    }

    [Fact]
    public async Task ActivateCharacterAsync_UnloadsPrevious_EnforcingSingleActiveCharacter()
    {
        var secondFree = _freeCharacter with { Id = "builtin.free-two", DisplayName = "Second Free" };
        var renderer = new SpyRenderer(RendererStatus.Ready);
        var settingsService = new SettingsService(new InMemorySettingsStore());
        await using var coordinator = new ActiveCharacterCoordinator(
            new FakeCatalog(_freeCharacter, secondFree),
            new AlwaysValidValidator(),
            new DefaultCharacterEntitlementService(),
            renderer,
            settingsService,
            NullLogger<ActiveCharacterCoordinator>.Instance);

        var first = await coordinator.ActivateCharacterAsync(_freeCharacter.Id);
        var second = await coordinator.ActivateCharacterAsync(secondFree.Id);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(1, renderer.UnloadCount);
        Assert.Equal(secondFree.Id, coordinator.ActiveCharacter?.Id);
        Assert.Equal(secondFree.Id, renderer.ActiveCharacterId);
        Assert.Equal(secondFree.Id, settingsService.Current.ActiveCharacterId);
    }

    [Fact]
    public async Task ActivateCharacterAsync_ReturnsRendererUnavailable_WhenSdkNotInstalled()
    {
        var renderer = new SpyRenderer(RendererStatus.SdkNotInstalled);
        var settingsService = new SettingsService(new InMemorySettingsStore());
        await using var coordinator = new ActiveCharacterCoordinator(
            new FakeCatalog(_freeCharacter),
            new AlwaysValidValidator(),
            new DefaultCharacterEntitlementService(),
            renderer,
            settingsService,
            NullLogger<ActiveCharacterCoordinator>.Instance);

        var result = await coordinator.ActivateCharacterAsync(_freeCharacter.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(CompanionState.RendererUnavailable, result.State);
        Assert.Equal(0, renderer.LoadCount);
        Assert.Equal(_freeCharacter.Id, settingsService.Current.ActiveCharacterId);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeCatalog(params CharacterDefinition[] characters) : ICharacterCatalogService
    {
        public Task<IReadOnlyList<CharacterDefinition>> GetCharactersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CharacterDefinition>>(characters);

        public Task<CharacterDefinition?> GetCharacterByIdAsync(string characterId, CancellationToken cancellationToken = default) =>
            Task.FromResult(characters.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<CharacterPack>> GetPacksAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CharacterPack>>([]);
    }

    private sealed class AlwaysValidValidator : ICharacterPackValidator
    {
        public CharacterValidationResult Validate(CharacterDefinition character) => CharacterValidationResult.Success;
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        private AppSettings _settings = AppSettings.Default;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_settings);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class SpyRenderer(RendererStatus status) : ILive2DRenderer
    {
        public RendererStatus Status { get; } = status;

        public string StatusMessage => Status == RendererStatus.SdkNotInstalled ? "SDK not installed" : "Ready";

        public string? ActiveCharacterId { get; private set; }

        public int LoadCount { get; private set; }

        public int UnloadCount { get; private set; }

        public Task InitializeAsync(RenderSurfaceConfig surfaceConfig, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task LoadCharacterAsync(CharacterDefinition character, CancellationToken cancellationToken = default)
        {
            LoadCount++;
            ActiveCharacterId = character.Id;
            return Task.CompletedTask;
        }

        public Task UnloadCharacterAsync(CancellationToken cancellationToken = default)
        {
            UnloadCount++;
            ActiveCharacterId = null;
            return Task.CompletedTask;
        }

        public void ResizeSurface(int width, int height, double dpiScale)
        {
        }

        public Task HandleInteractionAsync(
            CompanionInteractionType interactionType,
            double normalizedX,
            double normalizedY,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
