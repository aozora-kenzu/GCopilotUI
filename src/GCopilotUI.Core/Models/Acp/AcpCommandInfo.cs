namespace GCopilotUI.Core.Models.Acp;

// Informasi satu slash command yang diiklankan server ACP via available_commands_update
public sealed class AcpCommandInfo
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string InputHint { get; set; } = string.Empty;

    public string SlashName => Name.StartsWith('/') ? Name : $"/{Name}";
}
