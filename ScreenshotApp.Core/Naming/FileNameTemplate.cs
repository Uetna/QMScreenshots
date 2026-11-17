using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenshotApp.Core.Naming;

/// <summary>
/// Формирование имён файлов по шаблону вида <c>{yyyy}-{MM}-{dd}_{HH}-{mm}-{ss}</c>.
/// </summary>
public static class FileNameTemplate
{
    public const string DefaultTemplate = "{yyyy}-{MM}-{dd}_{HH}-{mm}-{ss}";

    private static readonly Regex TokenRegex = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    public static string Build(string? template, DateTimeOffset timestamp)
    {
        var effective = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template;

        var result = TokenRegex.Replace(effective, match =>
        {
            var format = match.Groups[1].Value;
            try
            {
                return timestamp.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                return match.Value;
            }
        });

        return Sanitize(result);
    }

    public static string Sanitize(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "screenshot";
        }

        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (Array.IndexOf(InvalidChars, ch) >= 0 || char.IsControl(ch))
            {
                builder.Append('-');
            }
            else
            {
                builder.Append(ch);
            }
        }

        var sanitized = Regex.Replace(builder.ToString(), @"\s+", " ").Trim(' ', '.');
        if (sanitized.Length == 0)
        {
            return "screenshot";
        }

        return sanitized.Length > 120 ? sanitized[..120] : sanitized;
    }

    public static string GetUniqueFilePath(string folder, string baseName, string extension)
    {
        Directory.CreateDirectory(folder);

        var normalizedExtension = extension.StartsWith('.') ? extension : "." + extension;
        var candidate = Path.Combine(folder, baseName + normalizedExtension);
        var counter = 1;

        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"{baseName}-{counter}{normalizedExtension}");
            counter++;
        }

        return candidate;
    }
}
