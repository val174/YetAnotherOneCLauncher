using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using YetAnotherOneCLauncher.Core.Debugging;
using YetAnotherOneCLauncher.Core.Model;
using YetAnotherOneCLauncher.Platform.Abstractions;

namespace YetAnotherOneCLauncher.App.Services;

/// <summary>Смена типа отладки в профиле 1Cv8.pfl для базы из лаунчера.</summary>
public interface IDebuggerProfileService
{
    /// <summary>Поддерживается ли изменение профиля на текущей ОС (Windows).</summary>
    bool IsSupported { get; }

    /// <summary>Сменить тип отладки у базы; ошибки возвращаются в результате.</summary>
    Task<DebuggerProfileEditResult> UpdateAsync(
        InfoBase infoBase,
        string target,
        bool dryRun,
        CancellationToken cancellationToken = default);
}

/// <summary>Обёртка над <see cref="DebuggerProfileEditor"/>: GUID из базы, при его отсутствии — поиск по имени.</summary>
public sealed class DebuggerProfileService : IDebuggerProfileService
{
    private readonly IPlatformPaths? _paths;
    private readonly ILogger<DebuggerProfileService> _logger;

    public DebuggerProfileService(
        IPlatformPaths? paths = null,
        ILogger<DebuggerProfileService>? logger = null)
    {
        _paths = paths;
        _logger = logger ?? NullLogger<DebuggerProfileService>.Instance;
    }

    public bool IsSupported => DebuggerProfileEditor.IsSupported;

    public async Task<DebuggerProfileEditResult> UpdateAsync(
        InfoBase infoBase,
        string target,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return new DebuggerProfileEditResult(
                false, string.Empty, "Работа с профилем отладки 1С поддерживается только в Windows.",
                null, null, null, false, dryRun, null, null);
        }

        if (Guid.TryParse(infoBase.Id, out var infoBaseId))
        {
            return await DebuggerProfileEditor.UpdateDebuggerTypeAsync(
                infoBaseId, target, new DebuggerProfileEditOptions { DryRun = dryRun, Logger = _logger }, cancellationToken)
                .ConfigureAwait(false);
        }

        var ibasesPaths = _paths is null ? null : new[] { _paths.PersonalInfoBaseListPath };
        return await DebuggerProfileEditor.UpdateDebuggerTypeForBaseAsync(
            infoBase.Name, target,
            new DebuggerProfileEditOptions { DryRun = dryRun, Logger = _logger, IbasesPaths = ibasesPaths },
            cancellationToken).ConfigureAwait(false);
    }
}
