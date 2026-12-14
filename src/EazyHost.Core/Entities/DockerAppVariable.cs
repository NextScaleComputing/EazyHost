using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("DockerAppVariables")]
public class DockerAppVariable
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DockerAppTemplateId { get; set; }
    public DockerAppTemplate Template { get; set; } = null!;

    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DockerAppVariableType Type { get; set; } = DockerAppVariableType.String;
    public string? DefaultValue { get; set; }
    public string? OptionsJson { get; set; }
    public bool IsRequired { get; set; } = true;
    public bool AutoGenerate { get; set; } = false;
    public int SortOrder { get; set; } = 0;
}

