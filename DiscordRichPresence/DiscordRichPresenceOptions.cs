using Microsoft.VisualStudio.Shell;
using System.ComponentModel;

namespace DiscordRichPresence
{
    public class DiscordRichPresenceOptions : DialogPage
    {
        [Category("Connection")]
        [DisplayName("Client ID")]
        [Description("Your Discord application client ID.")]
        public string ClientId { get; set; } = "";

        [Category("Display")]
        [DisplayName("Show line and column")]
        [Description("Show current line and column in Discord status.")]
        public bool ShowLineCol { get; set; } = true;

        [Category("Display")]
        [DisplayName("Show File name")]
        [Description("Show current file name in Discord status.")]
        public bool ShowFileName { get; set; } = true;

        [Category("Display")]
        [DisplayName("Show Solution name")]
        [Description("Show solution name in Discord status.")]
        public bool ShowSolutionName { get; set; } = true;
    }
}