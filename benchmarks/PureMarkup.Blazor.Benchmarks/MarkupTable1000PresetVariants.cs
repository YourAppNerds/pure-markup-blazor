using Baseline;
using PureMarkup.Blazor;
using static PureMarkup.Blazor.H;

namespace Bench;

/// <summary>The presets of <see cref="BenchPresets"/> read once: no preset cache lookup per use.</summary>
public static class BenchPresetFields
{
    public static readonly Preset<TdElement> Num = BenchPresets.Num;
    public static readonly Preset<AElement> Mail = BenchPresets.Mail;
}

/// <summary>Diagnostic: MarkupTable1000PresetFields with the presets in static fields, so the difference is the lookup in the getter.</summary>
public sealed class MarkupTable1000PresetFields : BenchMarkup, IBenchTarget
{
    public int SelectedId { get; set; } = 10;
    public void Select(int id) => SelectedId = id;
    public void Toggle() => SelectedId = SelectedId == 10 ? 20 : 10;

    protected override Node Render() =>
        Table().Class(BenchCss.Table).Children(
            Thead().Children(Tr().Children(Th().Text("Id"), Th().Text("Name"), Th().Text("Email"), Th().Text("Score"))),
            Tbody().Children(
                ForEach(BenchData.Rows, r => r.Id, r =>
                    Tr().Class(BenchCss.Selected, r.Id == SelectedId).Attr("data-id", r.Id).OnClick(() => Select(r.Id)).Children(
                        Td().Text(r.Id),
                        Td().Text(r.Name),
                        Td().Children(A().Use(BenchPresetFields.Mail).Attr("href", "mailto:" + r.Email).Text(r.Email)),
                        Td().Use(BenchPresetFields.Num).Text(r.Score)))));
}

/// <summary>Diagnostic: the same output as MarkupTable1000PresetInline without presets, so the difference is what .Use costs.</summary>
public sealed class MarkupTable1000PresetInline : BenchMarkup, IBenchTarget
{
    public int SelectedId { get; set; } = 10;
    public void Select(int id) => SelectedId = id;
    public void Toggle() => SelectedId = SelectedId == 10 ? 20 : 10;

    protected override Node Render() =>
        Table().Class(BenchCss.Table).Children(
            Thead().Children(Tr().Children(Th().Text("Id"), Th().Text("Name"), Th().Text("Email"), Th().Text("Score"))),
            Tbody().Children(
                ForEach(BenchData.Rows, r => r.Id, r =>
                    Tr().Class(BenchCss.Selected, r.Id == SelectedId).Attr("data-id", r.Id).OnClick(() => Select(r.Id)).Children(
                        Td().Text(r.Id),
                        Td().Text(r.Name),
                        Td().Children(A().Attr("rel", "nofollow").Attr("href", "mailto:" + r.Email).Text(r.Email)),
                        Td().Class(BenchCss.Num).Text(r.Score)))));
}
