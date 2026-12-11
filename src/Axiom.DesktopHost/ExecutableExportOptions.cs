using System.IO;
using System.Text.Json;
using Axiom.Bytecode;
using Axiom.Execution;

namespace Axiom.DesktopHost;

// IPC may select a known template variant, never a path to an arbitrary executable.
internal sealed record ExecutableExportOptions(string TemplateName, StandaloneApplicationMode Mode,
    bool EmbedResources, StandaloneWindowsMetadata? Metadata)
{
    public static ExecutableExportOptions Read(JsonElement payload, AxiomProject? project)
    {
        if (!payload.TryGetProperty("executableOptions", out var options))
            return new(StandaloneProgramFile.TemplateFileName, StandaloneApplicationMode.Console, false, null);
        if (options.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Недопустимые параметры экспорта EXE.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in options.EnumerateObject())
            if (!keys.Add(property.Name) || property.Name is not ("runner" or "applicationMode" or "embedResources" or "name" or "company" or "version" or "iconPath"))
                throw new ArgumentException("Неизвестный параметр экспорта EXE.");
        string? ReadString(string name)
        {
            if (!options.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException("Некорректный параметр EXE: " + name);
            return value.GetString();
        }
        var template = (ReadString("runner") ?? "standard") switch
        {
            "standard" => StandaloneProgramFile.TemplateFileName,
            "compressed" => "axiom-runner-compressed.exe",
            _ => throw new ArgumentException("Неизвестный шаблон EXE.")
        };
        var mode = (ReadString("applicationMode") ?? "console") switch
        {
            "auto" => StandaloneApplicationMode.Automatic,
            "console" => StandaloneApplicationMode.Console,
            "gui" => StandaloneApplicationMode.Graphical,
            _ => throw new ArgumentException("Неизвестный режим приложения.")
        };
        bool embed = false;
        if (options.TryGetProperty("embedResources", out var embedValue))
        {
            if (embedValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new ArgumentException("Некорректный выбор ресурсов EXE.");
            embed = embedValue.GetBoolean();
        }
        if (embed)
        {
            if (project is null) throw new ArgumentException("Для встраивания ресурсов нужен проект .axproj.");
            if (!payload.TryGetProperty("projectContentHash", out var hash) ||
                hash.ValueKind != JsonValueKind.String || hash.GetString() != project.ContentHash)
                throw new ArgumentException("Описание проекта изменилось. Повторите экспорт EXE.");
        }
        var name = ReadString("name");
        var company = ReadString("company");
        var version = ReadString("version");
        var icon = ReadString("iconPath");
        if (icon is not null && (!Path.IsPathFullyQualified(icon) ||
            !Path.GetExtension(icon).Equals(".ico", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Ожидался полный путь файла .ico.");
        var metadata = name is null && company is null && version is null && icon is null
            ? null : new StandaloneWindowsMetadata(name, company, version, icon);
        return new(template, mode, embed, metadata);
    }
}
