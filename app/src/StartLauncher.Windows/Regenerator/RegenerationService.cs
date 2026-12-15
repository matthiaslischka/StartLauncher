using StartLauncher.Core;
using StartLauncher.Core.Generation;
using StartLauncher.Core.Model;

namespace StartLauncher.Windows.Regenerator;

/// <summary>Plan warnings (⚠ markers) plus the result of applying the plan.</summary>
public sealed record RegenerationOutcome(GenerationPlan Plan, RegenerationResult Result)
{
    public IReadOnlyList<PlanWarning> Warnings => Plan.Warnings;
}

/// <summary>
/// Facade: <see cref="PlanBuilder"/> + <see cref="Regenerator.Apply"/>.
/// The caller decides whether the library is safe to regenerate (§7.2: never call this with a missing,
/// unreadable or unparseable library). Keep one instance per session (the environment caches pwsh lookup and
/// icon conversions). Calls are serialized internally, so it may be invoked from any thread.
/// </summary>
public sealed class RegenerationService
{
    private readonly object _gate = new();

    public RegenerationService(IGenerationEnvironment environment)
    {
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    public static RegenerationService ForCurrentUser() => new(WindowsGenerationEnvironment.ForCurrentUser());

    public IGenerationEnvironment Environment { get; }
    public AppPaths Paths => Environment.Paths;

    /// <summary>Builds the plan only (for ⚠ markers or test-run descriptors) without touching the disk.</summary>
    public GenerationPlan BuildPlan(ShortcutLibrary library) => PlanBuilder.Build(library, Environment);

    /// <summary>Makes the owned folders match <paramref name="library"/> exactly.</summary>
    public RegenerationOutcome Regenerate(ShortcutLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        lock (_gate)
        {
            var plan = PlanBuilder.Build(library, Environment);
            var result = Regenerator.Apply(plan, Environment.Paths);
            return new RegenerationOutcome(plan, result);
        }
    }

    public Task<RegenerationOutcome> RegenerateAsync(ShortcutLibrary library)
        => Task.Run(() => Regenerate(library));
}
