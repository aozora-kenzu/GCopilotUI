using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using GCopilotUI.App.ViewModels;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.App.Converters;

// Kumpulan value converter untuk status preflight, ACP engine, log level, dan chat bubble
public static class StatusConverters
{
    public static readonly IValueConverter PreflightReadinessBrush =
        new FuncValueConverter<PreflightReadinessState, IBrush>(state => state switch
        {
            PreflightReadinessState.Ready => Brush("#3fb950"),
            PreflightReadinessState.Checking => Brush("#58a6ff"),
            PreflightReadinessState.AuthRequired => Brush("#d29922"),
            PreflightReadinessState.CliMissing => Brush("#f85149"),
            PreflightReadinessState.Error => Brush("#f85149"),
            _ => Brush("#8b949e")
        });

    public static readonly IValueConverter PreflightItemBrush =
        new FuncValueConverter<PreflightItemState, IBrush>(state => state switch
        {
            PreflightItemState.Ok => Brush("#3fb950"),
            PreflightItemState.Warning => Brush("#e3b341"),
            PreflightItemState.ActionRequired => Brush("#d29922"),
            PreflightItemState.Error => Brush("#f85149"),
            _ => Brush("#8b949e")
        });

    public static readonly IValueConverter PreflightItemIcon =
        new FuncValueConverter<PreflightItemState, string>(state => state switch
        {
            PreflightItemState.Ok => "check-circle",
            PreflightItemState.Warning => "alert",
            PreflightItemState.ActionRequired => "alert",
            PreflightItemState.Error => "x",
            _ => "info"
        });

    public static readonly IValueConverter EngineStateBrush =
        new FuncValueConverter<AcpEngineState, IBrush>(state => state switch
        {
            AcpEngineState.Running => Brush("#3fb950"),
            AcpEngineState.Starting => Brush("#58a6ff"),
            AcpEngineState.Error => Brush("#f85149"),
            _ => Brush("#7d8590")
        });

    public static readonly IValueConverter LogLevelBrush =
        new FuncValueConverter<AppLogLevel, IBrush>(level => level switch
        {
            AppLogLevel.Error => Brush("#f85149"),
            AppLogLevel.Warning => Brush("#e3b341"),
            AppLogLevel.Debug => Brush("#7d8590"),
            _ => Brush("#58a6ff")
        });

    public static readonly IValueConverter ChatRoleBadgeBrush =
        new FuncValueConverter<ChatRole, IBrush>(role => role switch
        {
            ChatRole.User => Brush("#2f81f7"),
            ChatRole.Assistant => Brush("#bc8cff"),
            _ => Brush("#d29922")
        });

    public static readonly IValueConverter ChatRoleCardBrush =
        new FuncValueConverter<ChatRole, IBrush>(role => role switch
        {
            ChatRole.User => Brush("#161b22"),
            ChatRole.Assistant => Brush("#0d1117"),
            _ => Brush("#010409")
        });

    public static readonly IValueConverter ChatRoleLabel =
        new FuncValueConverter<ChatRole, string>(role => role switch
        {
            ChatRole.User => "YOU",
            ChatRole.Assistant => "COPILOT",
            _ => "SYSTEM"
        });

    public static readonly IValueConverter ToolStatusBrush =
        new FuncValueConverter<string?, IBrush>(status => (status ?? string.Empty).ToLowerInvariant() switch
        {
            "completed" or "done" or "succeeded" => Brush("#3fb950"),
            "failed" or "error" or "cancelled" => Brush("#f85149"),
            "in_progress" or "running" => Brush("#58a6ff"),
            _ => Brush("#d29922")
        });

    public static readonly IValueConverter NonEmptyStringToBool =
        new FuncValueConverter<string?, bool>(s => !string.IsNullOrWhiteSpace(s));

    public static readonly IValueConverter IntGreaterThanZeroToBool =
        new FuncValueConverter<int, bool>(n => n > 0);

    public static readonly IValueConverter MaximizeGlyphConverter =
        new FuncValueConverter<bool, string>(isMax => isMax ? "❐" : "□");

    public static readonly IValueConverter ToastKindBrush =
        new FuncValueConverter<ToastKind, IBrush>(kind => kind switch
        {
            ToastKind.Success => Brush("#3fb950"),
            ToastKind.Warning => Brush("#d29922"),
            ToastKind.Error => Brush("#f85149"),
            _ => Brush("#58a6ff")
        });

    public static readonly IValueConverter ModelDisplayName =
        new FuncValueConverter<string?, string>(model =>
            string.IsNullOrWhiteSpace(model) ? "CLI Default" : model);

    public static readonly IValueConverter PinButtonLabel =
        new FuncValueConverter<bool, string>(isPinned => isPinned ? "Unpin" : "Pin");

    public static readonly IValueConverter ErrorBoolBrush =
        new FuncValueConverter<bool, IBrush>(isErr => Brush(isErr ? "#f85149" : "#3fb950"));

    private static readonly ConcurrentDictionary<string, SolidColorBrush> BrushCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static SolidColorBrush Brush(string hex) =>
        BrushCache.GetOrAdd(hex, static h => new SolidColorBrush(Color.Parse(h)));
}

// Membandingkan nilai enum/string dengan parameter di XAML (mis. untuk tab aktif & filter log)
public sealed class EqualsParameterConverter : IValueConverter
{
    public static readonly EqualsParameterConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
