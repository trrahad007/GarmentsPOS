using Microsoft.AspNetCore.Mvc.Razor.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace GarmentsPOS.Web.TagHelpers;

/// <summary>
/// Renders a Lucide icon from the self-hosted sprite: <c>&lt;icon name="store" /&gt;</c>.
/// Icons are decorative (aria-hidden) unless a <see cref="Label"/> is given.
/// Available names: tools/build-icon-sprite.py.
/// </summary>
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper(IFileVersionProvider fileVersionProvider) : TagHelper
{
    private const string SpritePath = "/icons/sprite.svg";

    public required string Name { get; set; }

    /// <summary>Accessible name, for icons that carry meaning without visible text.</summary>
    public string? Label { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var sprite = fileVersionProvider.AddFileVersionToPath(ViewContext.HttpContext.Request.PathBase, SpritePath);
        var cssClass = output.Attributes.TryGetAttribute("class", out var existing) ? $"gp-icon {existing.Value}" : "gp-icon";

        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", cssClass);
        output.Attributes.SetAttribute("width", "20");
        output.Attributes.SetAttribute("height", "20");
        output.Attributes.SetAttribute("focusable", "false");
        if (string.IsNullOrEmpty(Label))
        {
            output.Attributes.SetAttribute("aria-hidden", "true");
        }
        else
        {
            output.Attributes.SetAttribute("role", "img");
            output.Attributes.SetAttribute("aria-label", Label);
        }

        output.Content.SetHtmlContent($"<use href=\"{System.Net.WebUtility.HtmlEncode(sprite)}#{System.Net.WebUtility.HtmlEncode(Name)}\"></use>");
    }
}
