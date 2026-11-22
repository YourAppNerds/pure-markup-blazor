namespace PureMarkupApp.Components;

/// <summary>
/// ReconnectModal.razor in the stock template: the dialog blazor.web.js shows while the server connection (circuit) is
/// lost. blazor.web.js finds it by id and sets the components-reconnect-* classes, so its names are fixed, not generated.
/// The script (wwwroot/js/ReconnectModal.js) opens and closes it and handles Retry and Resume.
/// </summary>
public sealed class ReconnectModal : MarkupComponent
{
    protected override Node Render() => Fragment(
        Script().Type("module").Src(Assets["js/ReconnectModal.js"]),
        Dialog().Id("components-reconnect-modal").Attr("data-nosnippet", true).Children(
            Div().Class("components-reconnect-container").Children(
                Div().Class("components-rejoining-animation").AriaHidden(true).Children(Div(), Div()),
                P().Class("components-reconnect-first-attempt-visible").Text("Rejoining the server..."),
                P().Class("components-reconnect-repeated-attempt-visible").Children(
                    Text("Rejoin failed... trying again in "), Span().Id("components-seconds-to-next-attempt"), Text(" seconds.")),
                P().Class("components-reconnect-failed-visible").Children(
                    Text("Failed to rejoin."), Br(), Text("Please retry or reload the page.")),
                Button().Id("components-reconnect-button").Class("components-reconnect-failed-visible").Text("Retry"),
                P().Class("components-pause-visible").Text("The session has been paused by the server."),
                P().Class("components-resume-failed-visible").Children(
                    Text("Failed to resume the session."), Br(), Text("Please retry or reload the page.")),
                Button().Id("components-resume-button").Class("components-pause-visible components-resume-failed-visible").Text("Resume"))));
}

/// <summary>ReconnectModal.razor.css in the stock template.</summary>
[Stylesheet]
public static class ReconnectModalCss
{
    private const string Modal = "#components-reconnect-modal";

    public static GlobalRule Hidden { get; } = Css.Global(
        ".components-reconnect-first-attempt-visible, .components-reconnect-repeated-attempt-visible, " +
        ".components-reconnect-failed-visible, .components-pause-visible, .components-resume-failed-visible, " +
        ".components-rejoining-animation",
        g => g.Display(Display.None));

    public static GlobalRule Shown { get; } = Css.Global(
        $"{Modal}.components-reconnect-show .components-reconnect-first-attempt-visible, " +
        $"{Modal}.components-reconnect-show .components-rejoining-animation, " +
        $"{Modal}.components-reconnect-paused .components-pause-visible, " +
        $"{Modal}.components-reconnect-resume-failed .components-resume-failed-visible, " +
        $"{Modal}.components-reconnect-retrying, " +
        $"{Modal}.components-reconnect-retrying .components-reconnect-repeated-attempt-visible, " +
        $"{Modal}.components-reconnect-retrying .components-rejoining-animation, " +
        $"{Modal}.components-reconnect-failed, " +
        $"{Modal}.components-reconnect-failed .components-reconnect-failed-visible",
        g => g.Display(Display.Block));

    public static Keyframes SlideUp { get; } = Css.Keyframes("components-reconnect-modal-slideUp", k => k
        .At("0%", s => s.Transform("translateY(30px) scale(0.95)"))
        .At("100%", s => s.Transform("translateY(0)")));

    public static Keyframes FadeIn { get; } = Css.Keyframes("components-reconnect-modal-fadeInOpacity", k => k
        .At("0%", s => s.Opacity(0))
        .At("100%", s => s.Opacity(1)));

    public static Keyframes FadeOut { get; } = Css.Keyframes("components-reconnect-modal-fadeOutOpacity", k => k
        .At("0%", s => s.Opacity(1))
        .At("100%", s => s.Opacity(0)));

    public static Keyframes Rejoining { get; } = Css.Keyframes("components-rejoining-animation", k => k
        .At("0%, 4.9%", s => s.Top(Px(40)).Left(Px(40)).Width(0).Height(0).Opacity(0))
        .At("5%", s => s.Top(Px(40)).Left(Px(40)).Width(0).Height(0).Opacity(1))
        .At("100%", s => s.Top(0).Left(0).Width(Px(80)).Height(Px(80)).Opacity(0)));

    public static GlobalRule Dialog { get; } = Css.Global(Modal, d => d
        .BackgroundColor("white")
        .Color(Hex("#212529"))
        .Width(Rem(20))
        .Margin("20vh auto")
        .Padding(Rem(2))
        .Border(0)
        .BorderRadius(Rem(0.5))
        .BoxShadow("0 3px 6px 2px rgba(0, 0, 0, 0.3)")
        .Opacity(0)
        .Prop("transition", "display 0.5s allow-discrete, overlay 0.5s allow-discrete")
        .Prop("animation", $"{FadeOut} 0.5s both")
        .Is("[open]", o => o
            .Prop("animation", $"{SlideUp} 1.5s cubic-bezier(.05, .89, .25, 1.02) 0.3s, {FadeIn} 0.5s ease-in-out 0.3s")
            .Prop("animation-fill-mode", "both"))
        .Is("::backdrop", b => b
            .BackgroundColor("rgba(0, 0, 0, 0.4)")
            .Prop("animation", $"{FadeIn} 0.5s ease-in-out")
            .Opacity(1))
        .Nest("p", p => p.Margin(0).TextAlign(TextAlign.Center))
        .Nest("button", b => b
            .Border(0)
            .BackgroundColor(Hex("#6b9ed2"))
            .Color(Hex("#ffffff"))
            .Padding(Px(4), Px(24))
            .BorderRadius(Px(4))
            .Hover(h => h.BackgroundColor(Hex("#3b6ea2")))
            .Active(a => a.BackgroundColor(Hex("#6b9ed2")))));

    public static GlobalRule Container { get; } = Css.Global(".components-reconnect-container", c => c
        .Display(Display.Flex)
        .FlexDirection(FlexDirection.Column)
        .AlignItems(AlignItems.Center)
        .Gap(Rem(1)));

    public static GlobalRule Animation { get; } = Css.Global(".components-rejoining-animation", a => a
        .Position(Position.Relative)
        .Width(Px(80))
        .Height(Px(80))
        .Nest("div", d => d
            .Position(Position.Absolute)
            .Border(Px(3), "solid", Hex("#0087ff"))
            .Opacity(1)
            .BorderRadius(Percent(50))
            .Prop("animation", $"{Rejoining} 1.5s cubic-bezier(0, 0.2, 0.8, 1) infinite"))
        .Nest("div:nth-child(2)", d => d.Prop("animation-delay", "-0.5s")));
}
