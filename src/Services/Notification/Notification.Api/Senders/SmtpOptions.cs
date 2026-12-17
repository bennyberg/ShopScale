using System.ComponentModel.DataAnnotations;

namespace ShopScale.NotificationService.Senders;

/// <summary>Configuration section "Smtp". Locally this points at Mailpit, which accepts anything.</summary>
public class SmtpOptions
{
    public const string SectionName = "Smtp";

    [Required]
    public string Host { get; set; } = "";

    [Range(1, 65535)]
    public int Port { get; set; } = 25;

    /// <summary>Sender, e.g. "ShopScale &lt;no-reply@shopscale.local&gt;".</summary>
    [Required]
    public string From { get; set; } = "";

    /// <summary>Optional login; Mailpit needs none.</summary>
    public string? UserName { get; set; }
    public string? Password { get; set; }
}
