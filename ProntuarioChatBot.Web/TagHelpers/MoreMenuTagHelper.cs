using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace ProntuarioChatBot.Web.TagHelpers;

/// <summary>
/// &lt;more-menu text="Mais opções"&gt;links e formulários&lt;/more-menu&gt; — ações menos usadas atrás de um botão "Mais".
/// Usa popover nativo: abre acima de tudo (a tabela não o corta) e fecha com Esc ou clique fora. Sem itens, não aparece.
/// </summary>
[HtmlTargetElement("more-menu")]
public sealed class MoreMenuTagHelper : TagHelper
{
    private const string Counter = "more-menu-count";

    public string? Text { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var items = await output.GetChildContentAsync();
        if (items.IsEmptyOrWhiteSpace) { output.SuppressOutput(); return; }

        var bag = ViewContext.HttpContext.Items;
        var number = (bag[Counter] as int? ?? 0) + 1;
        bag[Counter] = number;

        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "more");

        var button = new TagBuilder("button");
        button.AddCssClass(Text is null ? "btn btn-ghost btn-sm" : "btn btn-ghost");
        button.Attributes["type"] = "button";
        button.Attributes["popovertarget"] = $"more-{number}";
        button.InnerHtml.Append(Text ?? "Mais");
        button.InnerHtml.AppendHtml("<svg class=\"icon\" aria-hidden=\"true\"><use href=\"#i-chevron-down\"></use></svg>");

        output.Content.AppendHtml(button);
        output.Content.AppendHtml($"<div class=\"more-panel\" id=\"more-{number}\" popover>");
        output.Content.AppendHtml(items);
        output.Content.AppendHtml("</div>");
    }
}
