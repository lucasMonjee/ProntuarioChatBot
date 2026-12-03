using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.WebUtilities;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Web.TagHelpers;

/// <summary>&lt;icon name="users" /&gt; — ícone do sprite SVG (_Icons.cshtml).</summary>
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper : TagHelper
{
    public string Name { get; set; } = "";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var css = output.Attributes["class"]?.Value?.ToString();
        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", string.IsNullOrEmpty(css) ? "icon" : $"icon {css}");
        output.Attributes.SetAttribute("aria-hidden", "true");
        output.Content.SetHtmlContent($"<use href=\"#i-{HtmlEncoder.Default.Encode(Name)}\"></use>");
    }
}

/// <summary>&lt;badge tone="success"&gt;Ativo&lt;/badge&gt;</summary>
[HtmlTargetElement("badge")]
public sealed class BadgeTagHelper : TagHelper
{
    public string Tone { get; set; } = "neutral";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "span";
        output.Attributes.SetAttribute("class", $"badge badge-{Tone}");
    }
}

/// <summary>&lt;pager model="@Model.Page" /&gt; — paginação preservando filtros da query string.</summary>
[HtmlTargetElement("pager", TagStructure = TagStructure.WithoutEndTag)]
public sealed class PagerTagHelper : TagHelper
{
    public IPaged? Model { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (Model is null) { output.SuppressOutput(); return; }

        output.TagName = "nav";
        output.Attributes.SetAttribute("class", "pager");
        output.Attributes.SetAttribute("aria-label", "Paginação");

        var from = Model.Total == 0 ? 0 : (Model.Page - 1) * Model.PageSize + 1;
        var to = Math.Min(Model.Page * Model.PageSize, Model.Total);
        var sb = new System.Text.StringBuilder();
        sb.Append($"<span class=\"pager-info\">{from}–{to} de {Model.Total}</span>");
        if (Model.TotalPages > 1)
        {
            sb.Append("<ul class=\"pager-list\">");
            sb.Append(Item(Model.Page - 1, "<svg class=\"icon\"><use href=\"#i-chevron-left\"></use></svg>", Model.Page > 1, false, "Anterior"));
            foreach (var p in Window())
                sb.Append(p == 0 ? "<li class=\"gap\">…</li>" : Item(p, p.ToString(), true, p == Model.Page, $"Página {p}"));
            sb.Append(Item(Model.Page + 1, "<svg class=\"icon\"><use href=\"#i-chevron-right\"></use></svg>", Model.Page < Model.TotalPages, false, "Próxima"));
            sb.Append("</ul>");
        }
        output.Content.SetHtmlContent(sb.ToString());
    }

    private IEnumerable<int> Window()
    {
        var pages = new SortedSet<int> { 1, Model!.TotalPages };
        for (var i = Model.Page - 2; i <= Model.Page + 2; i++)
            if (i >= 1 && i <= Model.TotalPages) pages.Add(i);
        var last = 0;
        foreach (var p in pages)
        {
            if (last != 0 && p - last > 1) yield return 0;
            yield return p;
            last = p;
        }
    }

    private string Item(int page, string label, bool enabled, bool current, string title)
    {
        if (!enabled) return $"<li class=\"disabled\"><span>{label}</span></li>";
        var href = HtmlEncoder.Default.Encode(Url(page));
        return $"<li class=\"{(current ? "current" : "")}\"><a href=\"{href}\" title=\"{title}\">{label}</a></li>";
    }

    private string Url(int page)
    {
        var req = ViewContext.HttpContext.Request;
        var query = req.Query.Where(q => q.Key != "page").ToDictionary(q => q.Key, q => (string?)q.Value.ToString());
        query["page"] = page.ToString();
        return QueryHelpers.AddQueryString(req.Path, query);
    }
}

/// <summary>&lt;sort-link field="name" sort="@Model.Query.Sort" dir="@Model.Query.Dir"&gt;Nome&lt;/sort-link&gt;</summary>
[HtmlTargetElement("sort-link")]
public sealed class SortLinkTagHelper : TagHelper
{
    public string Field { get; set; } = "";
    public string? Sort { get; set; }
    public string? Dir { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var active = string.Equals(Sort, Field, StringComparison.OrdinalIgnoreCase);
        var desc = string.Equals(Dir, "desc", StringComparison.OrdinalIgnoreCase);
        var req = ViewContext.HttpContext.Request;
        var query = req.Query.Where(q => q.Key is not ("sort" or "dir" or "page"))
            .ToDictionary(q => q.Key, q => (string?)q.Value.ToString());
        query["sort"] = Field;
        query["dir"] = active && !desc ? "desc" : "asc";

        var label = (await output.GetChildContentAsync()).GetContent();
        var arrow = active ? (desc ? " ▼" : " ▲") : "";
        output.TagName = "a";
        output.Attributes.SetAttribute("href", QueryHelpers.AddQueryString(req.Path, query));
        output.Attributes.SetAttribute("class", active ? "sort-link active" : "sort-link");
        output.Content.SetHtmlContent(label + HtmlEncoder.Default.Encode(arrow));
    }
}

/// <summary>
/// &lt;form-field asp-for="Name" label="Nome" type="text|email|password|textarea|select|checkbox|date|datetime-local|number|tel" /&gt;
/// Gera rótulo, controle, dica e mensagem de validação com marcação padronizada.
/// </summary>
[HtmlTargetElement("form-field", Attributes = "asp-for")]
public sealed class FormFieldTagHelper(IHtmlGenerator generator) : TagHelper
{
    [HtmlAttributeName("asp-for")] public ModelExpression For { get; set; } = null!;
    public string? Label { get; set; }
    public string Type { get; set; } = "text";
    public string? Hint { get; set; }
    public string? Placeholder { get; set; }
    public string? Autocomplete { get; set; }
    public int Rows { get; set; } = 4;
    public bool Disabled { get; set; }
    public string? OptionLabel { get; set; }
    public IEnumerable<SelectListItem>? Items { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        var span = output.Attributes["class"]?.Value?.ToString();
        output.Attributes.SetAttribute("class", $"field {(Type == "checkbox" ? "field-check" : "")} {span}".Trim());

        var attrs = new Dictionary<string, object> { ["class"] = Type == "checkbox" ? "check" : "input" };
        if (!string.IsNullOrEmpty(Placeholder)) attrs["placeholder"] = Placeholder;
        if (!string.IsNullOrEmpty(Autocomplete)) attrs["autocomplete"] = Autocomplete;
        if (Disabled) attrs["disabled"] = "disabled";

        TagBuilder? input = Type switch
        {
            "textarea" => generator.GenerateTextArea(ViewContext, For.ModelExplorer, For.Name, Rows, 0, attrs),
            "select" => generator.GenerateSelect(ViewContext, For.ModelExplorer, OptionLabel, For.Name,
                Items ?? Enumerable.Empty<SelectListItem>(), false, attrs),
            "checkbox" => generator.GenerateCheckBox(ViewContext, For.ModelExplorer, For.Name, null, attrs),
            "password" => generator.GeneratePassword(ViewContext, For.ModelExplorer, For.Name, null, attrs),
            _ => GenerateTextBox(attrs),
        };

        var label = generator.GenerateLabel(ViewContext, For.ModelExplorer, For.Name, Label, null);
        if (For.Metadata.IsRequired && Type != "checkbox") label.AddCssClass("required");
        var validation = generator.GenerateValidationMessage(ViewContext, For.ModelExplorer, For.Name, null, "span",
            new { @class = "field-error" });

        if (Type == "checkbox")
        {
            output.Content.AppendHtml("<label class=\"check-label\">");
            output.Content.AppendHtml(input);
            var text = new TagBuilder("span");
            text.InnerHtml.Append(Label ?? For.Metadata.DisplayName ?? For.Name); // codificado pelo encoder da aplicação (acentos preservados)
            output.Content.AppendHtml(text);
            output.Content.AppendHtml("</label>");
        }
        else
        {
            output.Content.AppendHtml(label);
            output.Content.AppendHtml(input);
        }
        if (!string.IsNullOrEmpty(Hint))
        {
            var small = new TagBuilder("small");
            small.AddCssClass("hint");
            small.InnerHtml.Append(Hint);
            output.Content.AppendHtml(small);
        }
        output.Content.AppendHtml(validation);
    }

    private TagBuilder GenerateTextBox(Dictionary<string, object> attrs)
    {
        attrs["type"] = Type;
        var format = Type switch
        {
            "date" => "{0:yyyy-MM-dd}",
            "datetime-local" => "{0:yyyy-MM-ddTHH:mm}",
            _ => null,
        };
        return generator.GenerateTextBox(ViewContext, For.ModelExplorer, For.Name, For.Model, format, attrs);
    }
}
