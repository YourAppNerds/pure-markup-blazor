using Microsoft.AspNetCore.Components.Routing;

#if (GlobalClient)
namespace PureMarkupApp.Client.Layout;
#else
namespace PureMarkupApp.Components.Layout;
#endif

public sealed class NavMenu : MarkupComponent
{
    private static readonly (string Href, string Text, Rule Icon)[] Links =
    [
        ("", "Home", NavMenuCss.HomeIcon),
#if (SampleContent && (UseServer || UseWebAssembly))
        ("counter", "Counter", NavMenuCss.CounterIcon),
#endif
#if (SampleContent)
        ("weather", "Weather", NavMenuCss.WeatherIcon),
#endif
    ];

    // On a narrow screen, a click on a link also closes the menu (the stock template does the same).
    private static readonly string CloseMenu = $"document.querySelector('{NavMenuCss.Toggler.Selector}').click()";

    protected override Node Render() => Fragment(
        Div().Class(NavMenuCss.TopRow).Children(
            A().Class(NavMenuCss.Brand).Href("").Text("PureMarkupApp")),
        // The menu button on narrow screens: a checkbox, so it works before (and without) interactivity.
        Input().Type(InputType.Checkbox).Title("Navigation menu").Class(NavMenuCss.Toggler),
        Div().Class(NavMenuCss.Scrollable).Attr("onclick", CloseMenu).Children(
            Nav().Class(NavMenuCss.Nav).Children(
                ForEach(Links, l => l.Href, l =>
                    Div().Class(NavMenuCss.Item).Children(
                        Comp<NavLink>()
                            .Class(NavMenuCss.Link)
                            .Attr("href", l.Href)
                            .Match(l.Href == "" ? NavLinkMatch.All : NavLinkMatch.Prefix)
                            .Children(() => Fragment(
                                Span().Class(NavMenuCss.Icon).Class(l.Icon).AriaHidden(true),
                                Text(" " + l.Text))))))));
}

/// <summary>NavMenu.razor.css in the stock template.</summary>
[Stylesheet]
public static class NavMenuCss
{
    private static readonly Media Wide = Media.MinWidth(Px(641));

    public static Rule TopRow { get; } = Css.Rule(r => r
        .MinHeight(Rem(3.5))
        .Display(Display.Flex)
        .AlignItems(AlignItems.Center)
        .Padding(0, Rem(1))
        .Background("rgba(0, 0, 0, 0.4)"));

    public static Rule Brand { get; } = Css.Rule(r => r
        .FontSize(Rem(1.1))
        .Color(Hex("#ffffff"))
        .TextDecoration("none"));

    public static Rule Toggler { get; } = Css.Rule(r => r
        .Appearance("none")
        .Cursor("pointer")
        .Width(Rem(3.5))
        .Height(Rem(2.5))
        .Margin(0)
        .Color(Hex("#ffffff"))
        .Position(Position.Absolute)
        .Top(Rem(0.5))
        .Right(Rem(1))
        .Border(Px(1), "solid", "rgba(255, 255, 255, 0.1)")
        .BorderRadius(Px(6))
        .Background("url(\"data:image/svg+xml,%3csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 30 30'%3e%3cpath stroke='rgba%28255, 255, 255, 0.55%29' stroke-linecap='round' stroke-miterlimit='10' stroke-width='2' d='M4 7h22M4 15h22M4 23h22'/%3e%3c/svg%3e\") no-repeat center/1.75rem rgba(255, 255, 255, 0.1)")
        .Checked(c => c.BackgroundColor("rgba(255, 255, 255, 0.5)"))
        .Media(Wide, m => m.Display(Display.None)));

    public static Rule Scrollable { get; } = Css.Rule(r => r
        .Display(Display.None)
        .Nest(Toggler.Selector + ":checked ~ &", s => s.Display(Display.Block))
        .Media(Wide, m => m
            // Never collapse the sidebar on wide screens; let it scroll for tall menus.
            .Display(Display.Block)
            .Height("calc(100vh - 3.5rem)")
            .OverflowY(OverflowY.Auto)));

    public static Rule Nav { get; } = Css.Rule(r => r
        .Display(Display.Flex)
        .FlexDirection(FlexDirection.Column)
        .Padding(Rem(1), 0));

    public static Rule Item { get; } = Css.Rule(r => r
        .FontSize(Rem(0.9))
        .Padding(0, Rem(1), Rem(0.5)));

    public static Rule Link { get; } = Css.Rule(r => r
        .Color(Hex("#d7d7d7"))
        .BorderRadius(Px(4))
        .Height(Rem(3))
        .Display(Display.Flex)
        .AlignItems(AlignItems.Center)
        .Padding(0, Rem(1))
        .TextDecoration("none")
        .Hover(h => h.Background("rgba(255, 255, 255, 0.1)").Color(Hex("#ffffff")))
        .Is(".active", a => a.Background("rgba(255, 255, 255, 0.37)").Color(Hex("#ffffff")), state: true));

    public static Rule Icon { get; } = Css.Rule(r => r
        .Display(Display.InlineBlock)
        .Position(Position.Relative)
        .Width(Rem(1.25))
        .Height(Rem(1.25))
        .MarginRight(Rem(0.75))
        .Top(Px(-1))
        .BackgroundSize("cover"));

    // Bootstrap Icons (MIT) as data URLs, as in the stock template.
    public static Rule HomeIcon { get; } = Css.Rule(r => r.BackgroundImage(
        "url(\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='16' height='16' fill='white' class='bi bi-house-door-fill' viewBox='0 0 16 16'%3E%3Cpath d='M6.5 14.5v-3.505c0-.245.25-.495.5-.495h2c.25 0 .5.25.5.5v3.5a.5.5 0 0 0 .5.5h4a.5.5 0 0 0 .5-.5v-7a.5.5 0 0 0-.146-.354L13 5.793V2.5a.5.5 0 0 0-.5-.5h-1a.5.5 0 0 0-.5.5v1.293L8.354 1.146a.5.5 0 0 0-.708 0l-6 6A.5.5 0 0 0 1.5 7.5v7a.5.5 0 0 0 .5.5h4a.5.5 0 0 0 .5-.5Z'/%3E%3C/svg%3E\")"));

#if (SampleContent && (UseServer || UseWebAssembly))
    public static Rule CounterIcon { get; } = Css.Rule(r => r.BackgroundImage(
        "url(\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='16' height='16' fill='white' class='bi bi-plus-square-fill' viewBox='0 0 16 16'%3E%3Cpath d='M2 0a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V2a2 2 0 0 0-2-2H2zm6.5 4.5v3h3a.5.5 0 0 1 0 1h-3v3a.5.5 0 0 1-1 0v-3h-3a.5.5 0 0 1 0-1h3v-3a.5.5 0 0 1 1 0z'/%3E%3C/svg%3E\")"));

#endif
#if (SampleContent)
    public static Rule WeatherIcon { get; } = Css.Rule(r => r.BackgroundImage(
        "url(\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='16' height='16' fill='white' class='bi bi-list-nested' viewBox='0 0 16 16'%3E%3Cpath fill-rule='evenodd' d='M4.5 11.5A.5.5 0 0 1 5 11h10a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5zm-2-4A.5.5 0 0 1 3 7h10a.5.5 0 0 1 0 1H3a.5.5 0 0 1-.5-.5zm-2-4A.5.5 0 0 1 1 3h10a.5.5 0 0 1 0 1H1a.5.5 0 0 1-.5-.5z'/%3E%3C/svg%3E\")"));
#endif
}
