using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using StopwatchOverlay.Desktop.Controls;
using StopwatchOverlay.Platform;
using Avalonia.VisualTree;
using StopwatchOverlay;
using StopwatchOverlay.Desktop.Views;

internal static class SettingsAppearanceNativeChecks
{
    const string Output="design/one-piece-v2/settings/appearance-implemented";
    static void Save(Window window,string name)
    {
        Directory.CreateDirectory(Output);var root=(Control)window.Content!;
        using var bitmap=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(root.Bounds.Width),(int)Math.Ceiling(root.Bounds.Height)),new Vector(96,96));bitmap.Render(root);bitmap.Save(Path.Combine(Output,name+".png"));
    }
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static T Find<T>(Window window,string name) where T:Control=>window.GetVisualDescendants().OfType<T>().First(c=>c.Name==name);
    static void Require(bool value,string message){if(!value)throw new Exception(message);}
    static SettingsWindow Open(AppSettings? settings=null)
    {
        typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.ThemeResources")!.GetMethod("ApplyApplication",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[AppThemeCatalog.Nika]);
        var window=new SettingsWindow(settings??new AppSettings{ThemeMode=AppThemeCatalog.Nika}){ShowActivated=false,ShowInTaskbar=false};
        var nav=window.FindControl<ListBox>("NavigationList")!;nav.SelectedItem=nav.Items.OfType<ListBoxItem>().Single(i=>Equals(i.Tag,"Appearance"));
        window.Show();ClockOverlayChecks.Pump(60);return window;
    }
    internal static void LayoutAndActions()
    {
        DesktopPetSizeGestures();
        var settings=new AppSettings{ThemeMode=AppThemeCatalog.Nika,OverlayTheme=OverlayThemeCatalog.Nika,TimeFormat=1};var window=Open(settings);
        try
        {
            Require(window.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="AppearanceAppTab"),"Appearance sections have not been integrated.");
            var petSize = Find<Slider>(window, "DesktopPetSizeSlider");
            Require(petSize.IsVisible && petSize.Bounds.Width > 0, "App & panels must show the Luffy size slider.");
            petSize.Value = 125;
            Require(settings.DesktopPetSizePercent == 125, "The Nika Appearance slider must update Luffy's size.");
            int changes=0;Action<SettingsChangeKind> changed=_=>changes++;
            typeof(SettingsWindow).GetEvent("SettingsChanged",Hidden)!.GetAddMethod(true)!.Invoke(window,[changed]);
            var clock=Find<Button>(window,"AppearanceClockTab");clock.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));ClockOverlayChecks.Pump(30);
            Save(window,"floating-clock");
            Require(window.FindControl<ComboBox>("OverlayThemeCombo")!.IsEffectivelyVisible,"Clock section does not show its existing theme control.");
            window.FindControl<ComboBox>("OverlayThemeCombo")!.SelectedItem=OverlayThemeCatalog.Midnight;
            ClockOverlayChecks.Pump(200);Save(window,"classic-clock");Require(settings.ThemeMode==AppThemeCatalog.Nika&&settings.OverlayTheme==OverlayThemeCatalog.Midnight,"Clock theme changed the application theme.");
            Require(window.FindControl<ComboBox>("FontCombo")!.IsEffectivelyVisible,"Legacy clock controls were lost.");
            window.FindControl<ComboBox>("OverlayThemeCombo")!.SelectedItem=OverlayThemeCatalog.Pirate;ClockOverlayChecks.Pump(200);
            window.FindControl<Expander>("TransparencyDetailsExpander")!.IsExpanded=true;Find<ScrollViewer>(window,"AppearanceFormScroll").ScrollToEnd();ClockOverlayChecks.Pump(40);
            Require(window.FindControl<Expander>("TransparencyDetailsExpander")!.GetVisualDescendants().OfType<CheckBox>().Count()==9,"Pirate transparency options were lost.");Save(window,"pirate-clock-more");
            window.FindControl<ComboBox>("OverlayThemeCombo")!.SelectedItem=OverlayThemeCatalog.Nika;ClockOverlayChecks.Pump(40);
            Find<Button>(window,"AppearanceOpenStopwatch").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require((string)typeof(SettingsWindow).GetProperty("CurrentCategory",Hidden)!.GetValue(window)! == "StopwatchAppearance","Detailed clock style link did not navigate.");
            Require(changes==3,"Section navigation persisted settings.");
            var stepper = window.FindControl<StopwatchValueStepper>("PageScaleStepper")!;
            var entry = stepper.FindControl<TextBox>("Entry")!;
            var increase = stepper.FindControl<Button>("Increase")!;
            var decrease = stepper.FindControl<Button>("Decrease")!;
            var error = window.FindControl<TextBlock>("PageScaleError")!;
            void Submit(string value)
            {
                entry.Text = value;
                entry.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            }
            Submit("93");
            increase.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(settings.UiScalePercent == 98 && entry.Text == "98", "A five-point step lost the typed scale.");
            Submit("126");
            Require(error.IsVisible && settings.UiScalePercent == 98, "An invalid scale changed the settings.");
            entry.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Escape });
            Require(!error.IsVisible && entry.Text == "98", "Escape did not restore the current page scale.");
            Submit("72");
            decrease.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(settings.UiScalePercent == 70 && !decrease.IsEnabled, "The page scale goes below its minimum.");
            Submit("124");
            increase.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(settings.UiScalePercent == 125 && !increase.IsEnabled, "The page scale exceeds its maximum.");
        }
        finally{window.Close();}
    }
    private static void DesktopPetSizeGestures()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika, DesktopPetSizePercent = 125 };
        Theme(settings.ThemeMode);
        var controller = (ControllerWindow)typeof(ControllerWindow).GetConstructor(Hidden, null, [typeof(AppSettings)], null)!.Invoke([settings]);
        SettingsWindow? window = null;
        try
        {
            // The preview controller exercises the real event wiring without touching user settings.
            typeof(ControllerWindow).GetMethod("SettingsButton_Click", Hidden)!.Invoke(controller, [null, new RoutedEventArgs()]);
            window = (SettingsWindow)typeof(ControllerWindow).GetField("_settingsWindow", Hidden)!.GetValue(controller)!;
            var nav = window.FindControl<ListBox>("NavigationList")!;
            nav.SelectedItem = nav.Items.OfType<ListBoxItem>().Single(i => Equals(i.Tag, "Appearance"));
            ClockOverlayChecks.Pump(60);
            var slider = Find<Slider>(window, "DesktopPetSizeSlider");
            Require(slider.TickFrequency == 1 && slider.SmallChange == 1, "Luffy size must use one-percent steps.");

            var reportResult = typeof(SettingsWindow).GetMethod("ReportPersistenceResult", Hidden)!;
            var saved = typeof(SettingsWindow).GetField("_settingsSaved", Hidden)!;
            bool PersistenceReported() => (bool)saved.GetValue(window)!;
            void ResetPersistenceResult() => reportResult.Invoke(window, [false]);

            var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
            var pointer = new Avalonia.Input.Pointer(1243, PointerType.Mouse, true);
            var point = thumb.TranslatePoint(new Point(3, 3), window)!.Value;
            ResetPersistenceResult();
            thumb.RaiseEvent(new PointerPressedEventArgs(thumb, pointer, window, point, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1) { Handled = true });
            slider.Value = 126;
            Require(settings.DesktopPetSizePercent == 126 && !PersistenceReported(), "Handled thumb press did not defer saving a live size update.");

            window.FindControl<Slider>("UiScaleSlider")!.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Require(!PersistenceReported(), "Losing focus on another slider ended the Luffy adjustment.");
            var blink = window.FindControl<CheckBox>("BlinkCheck")!;
            blink.IsChecked = !(blink.IsChecked ?? false);
            Require(PersistenceReported(), "A different setting must still save during a Luffy adjustment.");
            ResetPersistenceResult();
            slider.Value = 127;
            Require(settings.DesktopPetSizePercent == 127 && !PersistenceReported(), "A subsequent drag step saved before the release.");
            thumb.RaiseEvent(new PointerReleasedEventArgs(thumb, pointer, window, point, 1,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left) { Handled = true });
            Require(PersistenceReported(), "Handled thumb release did not save the final size.");

            ResetPersistenceResult();
            void IncreaseSize() => slider.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Right });
            IncreaseSize();
            IncreaseSize();
            Require(settings.DesktopPetSizePercent == 129 && !PersistenceReported(), "Repeated arrow presses must adjust by one percent without saving mid-gesture.");
            slider.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Avalonia.Input.Key.Right, Handled = true });
            Require(PersistenceReported(), "Handled keyboard release did not save the final size.");

            ResetPersistenceResult();
            IncreaseSize();
            Require(settings.DesktopPetSizePercent == 130 && !PersistenceReported(), "The closing test did not start with a pending size.");
            window.Close();
            Require(PersistenceReported(), "Closing Settings did not save the last size.");
        }
        finally
        {
            window?.Close();
            controller.Close();
        }
    }
    internal static void Presentation()
    {
        var type=typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.DesktopPageAppearance");
        Require(type!=null,"Application scale and background consumers are missing.");
        var settings=new AppSettings{ThemeMode=AppThemeCatalog.Nika,UiScalePercent=90};
        Page("Initialize",settings);var window=Open(settings);var overlay=new OverlayWindow{ShowActivated=false,ShowInTaskbar=false};
        ControllerWindow? controller=null;
        try
        {
            overlay.Show();var position=overlay.Position;var size=overlay.ClientSize;
            foreach(double percent in new[]{70d,90d,125d})
            {
                settings.UiScalePercent=percent;Page("Apply",settings,true);ClockOverlayChecks.Pump(60);
                Require(window.Content is LayoutTransformControl transform&&Math.Abs(transform.LayoutTransform!.Value.M11-percent/100)<.001,"Page scale was not applied.");
                Require(overlay.Content is not LayoutTransformControl&&overlay.Position==position&&overlay.ClientSize==size,"Page scale changed the floating overlay.");
                var done=Find<Button>(window,"SettingsDone");var point=done.TranslatePoint(default,window)!.Value;
                Require(point.X>=0&&point.Y>=0&&point.Y+done.Bounds.Height*percent/100<=window.ClientSize.Height+1,"Scale moved Done outside the window.");
                Save(window,"scale-"+percent);
            }
            var second=Open(settings);try{Require(second.Content is LayoutTransformControl transform&&transform.LayoutTransform!.Value.M11==1.25,"New pages do not inherit page scale.");}finally{second.Close();}
            controller=(ControllerWindow)typeof(ControllerWindow).GetConstructor(Hidden,null,[typeof(AppSettings)],null)!.Invoke([settings]);
            controller.ShowActivated=false;controller.ShowInTaskbar=false;controller.Show();ClockOverlayChecks.Pump(60);
            var frame=controller.FindControl<Grid>("ControllerFrame")!;
            var end=frame.TranslatePoint(new Point(frame.Bounds.Width,frame.Bounds.Height),controller)!.Value;
            Require(Math.Abs(end.X-controller.ClientSize.Width)<=1&&Math.Abs(end.Y-controller.ClientSize.Height)<=1,"Zoomed controller does not fit its native window.");
            // The existing interaction-end callback must apply the pending value without persisting sample settings.
            settings.UiScalePercent=70;Page("Apply",settings,false);
            Require(((LayoutTransformControl)window.Content!).LayoutTransform!.Value.M11==1.25,"Scale changed during slider adjustment.");
            typeof(ControllerWindow).GetField("_pendingPageScale",Hidden)!.SetValue(controller,true);
            typeof(ControllerWindow).GetMethod("CompleteSettingsInteraction",Hidden)!.Invoke(controller,null);
            Require(((LayoutTransformControl)window.Content!).LayoutTransform!.Value.M11==.7,"Ending slider adjustment did not apply scale.");
        }
        finally{controller?.Close();overlay.Close();window.Close();Page("Shutdown");}
    }
    static object? Page(string method,params object[] args)=>typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.DesktopPageAppearance")!.GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,args);
    static object? PageField(string field)=>typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.DesktopPageAppearance")!.GetField(field,BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null);
    static void Theme(string theme)=>typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.ThemeResources")!.GetMethod("ApplyApplication",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[theme]);
    internal static void BackgroundsAndRestoration()
    {
        var settings=new AppSettings{ThemeMode=AppThemeCatalog.Nika,PanelBackgroundId=AppBackgroundCatalog.FestiveChalk};
        Page("Initialize",settings);var window=Open(settings);
        try
        {
            var decoded=PageField("_image");Require(decoded!=null,"Built-in background was not decoded.");
            var frame=window.GetVisualDescendants().OfType<StopwatchFrameSurface>().First();Require(frame.Pattern is ImageBrush,"Shared panel does not consume the background pattern.");
            settings.PanelBackgroundStrength=45;Page("Apply",settings,true);Require(ReferenceEquals(decoded,PageField("_image")),"Strength adjustment decoded the same image again.");
            Require(((ImageBrush)frame.Pattern!).Opacity==.45,"Background strength did not reach the panel.");
            Find<ScrollViewer>(window,"AppearanceFormScroll").ScrollToEnd();ClockOverlayChecks.Pump(60);Save(window,"background-pattern");
            settings.PanelBackgroundId=AppBackgroundCatalog.ThemeDefault;Page("Apply",settings,true);Require(frame.Pattern==null&&PageField("_image")==null,"Theme default retained the old pattern.");
            var custom=new CustomAppBackground{Id=Guid.NewGuid().ToString("N"),DisplayName="Unavailable sample"};custom.FileName="custom-"+custom.Id+".png";
            settings.CustomBackgrounds.Add(custom);settings.PanelBackgroundId="custom:"+custom.Id;Page("Apply",settings,true);
            Require(settings.PanelBackgroundId=="custom:"+custom.Id&&PageField("_image")==null,"Unavailable custom background changed the saved choice.");
            Require(typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.DesktopPageAppearance")!.GetProperty("BackgroundWarning",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!=null,"Unavailable background has no user feedback.");
            settings.PanelBackgroundId=AppBackgroundCatalog.ThemeDefault;Page("Apply",settings,true);
            foreach(string theme in new[]{AppThemeCatalog.Midnight,AppThemeCatalog.Nika,AppThemeCatalog.Pirate,AppThemeCatalog.Nika})
            {
                window.FindControl<ComboBox>("ThemeCombo")!.SelectedItem=theme;Theme(theme);ClockOverlayChecks.Pump(200);
                typeof(SettingsWindow).GetMethod("UpdatePreviewSafely",Hidden)!.Invoke(window,null);ClockOverlayChecks.Pump(40);
                Require(window.Content is LayoutTransformControl,"Theme replacement lost page scale.");
                Require((Page("Content",window) is StopwatchFrameSurface)==(theme==AppThemeCatalog.Nika),$"Theme {theme} retained {Page("Content",window)?.GetType().Name} instead of its shell.");
                Require(window.FindControl<Button>("BrowseThemes")!.IsEffectivelyVisible,"Theme switch detached the Appearance controls.");
                if(theme!=AppThemeCatalog.Nika)
                {
                    Require(window.FindControl<Button>("AddBackgroundButton")!.Margin==new Thickness(8,0,0,0),"Theme switch lost the original button layout.");
                    Require(window.FindControl<ControllerTypographyPicker>("NikaTypographyPicker")!.Items.Count==4,"Theme switching lost Nika choices.");
                }
            }
        }
        finally{window.Close();Page("Shutdown");}
    }
    internal static void ApplicationThemes()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika };
        var window = Open(settings);
        try
        {
            var browse = window.FindControl<Button>("BrowseThemes")!;
            var originalOverlay = settings.OverlayTheme;
            ApplicationThemePicker? Gallery() => window.GetVisualDescendants().OfType<ApplicationThemePicker>().SingleOrDefault();
            Require(browse.IsEffectivelyVisible && Gallery() == null, "Appearance opened with the theme gallery expanded.");
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClockOverlayChecks.Pump(60);
            foreach (string theme in AppThemeCatalog.All)
            {
                var list = Gallery()!.FindControl<ListBox>("Themes")!;
                Require(list.ItemCount == AppThemeCatalog.All.Count, "Incomplete theme gallery.");
                list.SelectedIndex = Array.IndexOf(AppThemeCatalog.All.ToArray(), theme);
                Theme(theme);
                typeof(SettingsWindow).GetMethod("UpdatePreviewSafely", Hidden)!.Invoke(window, null);
                ClockOverlayChecks.Pump(60);
                Require(settings.ThemeMode == theme && settings.OverlayTheme == originalOverlay &&
                    Equals(((ListBoxItem)Gallery()!.FindControl<ListBox>("Themes")!.SelectedItem!).Tag, theme),
                    "Theme selection did not survive the Settings layout change.");
            }
            Gallery()!.FindControl<Button>("Back")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(Gallery() == null && browse.IsEffectivelyVisible, "Back did not restore the compact theme row.");
        }
        finally { window.Close(); Page("Shutdown"); }
    }

    internal static void ControllerMaps()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika, NikaBackground = "lagoon-cartography" };
        var window = Open(settings);
        try
        {
            var browse = Find<Button>(window, "BrowseControllerMaps");
            ListBox OpenMaps()
            {
                browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ClockOverlayChecks.Pump(60);
                return Find<ListBox>(window, "Maps");
            }
            var maps = OpenMaps();
            var choices = NikaThemeCatalog.Backgrounds;
            Require(maps.ItemCount == choices.Count && choices[maps.SelectedIndex].Id == "lagoon-cartography",
                "Opening the map gallery changed the saved map.");
            for (int i = 0; i < choices.Count; i++)
            {
                maps.SelectedIndex = i;
                Require(settings.NikaBackground == choices[i].Id, "Map selection did not reach Settings.");
            }
            var gallery = window.GetVisualDescendants().OfType<ControllerMapPicker>().Single();
            gallery.FindControl<Button>("Back")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(browse.IsEffectivelyVisible && OpenMaps().SelectedIndex == choices.Count - 1,
                "Returning to the gallery lost the selected map.");
        }
        finally { window.Close(); }
    }

    internal static void SidebarArtwork()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika, NikaSidebarArtwork = "kozuki-crane" };
        var window = Open(settings);
        try
        {
            var browse = Find<Button>(window, "BrowseSidebarArtwork");
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClockOverlayChecks.Pump(60);
            var list = Find<ListBox>(window, "Artworks");
            var choices = NikaThemeCatalog.Artworks;
            Require(list.ItemCount == choices.Count && choices[list.SelectedIndex].Id == "kozuki-crane",
                "Opening the gallery lost the saved sidebar artwork.");
            for (int i = 0; i < list.ItemCount; i++)
            {
                list.SelectedIndex = i;
                var tile = (ListBoxItem)list.Items[i]!;
                var crop = (Canvas)((Viewbox)tile.Content!).Child!;
                var mural = crop.Children.OfType<NikaArtwork>().Single(x => x.Part == "Mural");
                Require(settings.NikaSidebarArtwork == choices[i].Id && mural.Choice == choices[i].Id
                    && mural.Opacity == (choices[i].Id == "sun-warrior" ? .56 : .50),
                    "Sidebar artwork or opacity differs from its tile.");
            }
            var gallery = window.GetVisualDescendants().OfType<SidebarArtworkPicker>().Single();
            gallery.FindControl<Button>("Back")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(browse.IsEffectivelyVisible, "Back did not restore the Appearance page.");
        }
        finally { window.Close(); }
    }

    internal static void BackgroundPicker()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika };
        var window = Open(settings);
        string root = Path.Combine(Path.GetTempPath(), "stopwatch-picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var browse = Find<Button>(window, "BrowseApplicationBackgrounds");
            browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClockOverlayChecks.Pump(60);
            var picker = Find<ApplicationBackgroundPicker>(window, "ApplicationBackgroundPicker");
            RadioButton[] Choices() => picker.GetVisualDescendants().OfType<RadioButton>().ToArray();
            void Choose(RadioButton tile) => typeof(RadioButton).GetMethod("OnClick", Hidden)!.Invoke(tile, null);
            Require(Choices().Length == 10 && Choices().Count(t => t.IsChecked == true) == 1, "The initial gallery is incomplete.");
            foreach (var tile in Choices())
            {
                Choose(tile);
                Require(settings.PanelBackgroundId == ((AppBackgroundChoice)tile.Tag!).Id, "Tile selection did not update Settings.");
            }
            string source = Path.Combine(root, "My pattern.jpg");
            using (var asset = Avalonia.Platform.AssetLoader.Open(new Uri("avares://StopwatchOverlay.Desktop/Assets/Backgrounds/azure-mosaic.jpg")))
            using (var file = File.Create(source)) asset.CopyTo(file);
            string library = Path.Combine(root, "library"), saved = Path.Combine(root, "settings.json");
            Task Invoke(string method, params object[] args) =>
                (Task)typeof(SettingsWindow).GetMethod(method, Hidden)!.Invoke(window, args)!;
            Invoke("ImportBackgroundAsync", source, saved, library).GetAwaiter().GetResult();
            ClockOverlayChecks.Pump(60);
            var selected = Choices().Single(t => t.IsChecked == true);
            var imported = (AppBackgroundChoice)selected.Tag!;
            var remove = picker.FindControl<Button>("Remove")!;
            Require(Choices().Length == 11 && imported.IsCustom && remove.IsEnabled && File.Exists(imported.FilePath) &&
                SettingsStore.Load(saved).PanelBackgroundId == imported.Id, "Imported tile or saved selection is missing.");
            Invoke("RemoveSelectedBackgroundAsync", saved, library).GetAwaiter().GetResult();
            ClockOverlayChecks.Pump(60);
            Require(Choices().Length == 10 && ((AppBackgroundChoice)Choices().Single(t => t.IsChecked == true).Tag!).IsThemeDefault &&
                !remove.IsEnabled && !File.Exists(imported.FilePath) && File.Exists(source) && SettingsStore.Load(saved).CustomBackgrounds.Count == 0,
                "Removal did not restore the default or touched the import source.");
            picker.FindControl<Button>("Back")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(browse.IsEffectivelyVisible && !window.GetVisualDescendants().OfType<ApplicationBackgroundPicker>().Any(),
                "Back did not restore the Appearance controls.");
        }
        finally
        {
            window.Close();
            Directory.Delete(root, true);
        }
    }

    internal static void BackgroundStrength()
    {
        var settings = new AppSettings { ThemeMode = AppThemeCatalog.Nika, PanelBackgroundStrength = 25 };
        var window = Open(settings);
        try
        {
            var stepper = Find<StopwatchValueStepper>(window, "BackgroundStrengthStepper");
            var slider = Find<Slider>(window, "BackgroundStrengthSlider");
            var entry = stepper.FindControl<TextBox>("Entry")!;
            var increase = stepper.FindControl<Button>("Increase")!;
            var decrease = stepper.FindControl<Button>("Decrease")!;
            var error = Find<TextBlock>(window, "BackgroundStrengthError");
            var choice = window.FindControl<ComboBox>("BackgroundCombo")!;
            void Key(Avalonia.Input.Key key) => entry.RaiseEvent(new Avalonia.Input.KeyEventArgs
                { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key });
            Require(!stepper.IsEnabled && !slider.IsEnabled, "Theme default enabled pattern strength.");
            choice.SelectedItem = choice.Items.OfType<AppBackgroundChoice>().First(c => !c.IsThemeDefault);
            Require(stepper.IsEnabled && slider.IsEnabled && entry.Text == "25", "Picking a pattern did not enable its stored strength.");
            slider.Value = 30;
            Require(entry.Text == "30" && settings.PanelBackgroundStrength == 30, "The slider did not update the entry and settings.");
            entry.Text = "44";
            Key(Avalonia.Input.Key.Enter);
            Require(settings.PanelBackgroundStrength == 44, "Typed strength did not reach settings.");
            increase.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!increase.IsEnabled && settings.PanelBackgroundStrength == 45, "The plus button missed the maximum.");
            entry.Text = "46";
            Key(Avalonia.Input.Key.Enter);
            Require(error.IsVisible && settings.PanelBackgroundStrength == 45, "Invalid input changed the strength.");
            Key(Avalonia.Input.Key.Escape);
            Require(!error.IsVisible && entry.Text == "45", "Escape did not restore the value.");
            slider.Value = 11;
            decrease.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!decrease.IsEnabled && settings.PanelBackgroundStrength == 10, "The minus button missed the minimum.");
            choice.SelectedItem = choice.Items.OfType<AppBackgroundChoice>().Single(c => c.IsThemeDefault);
            Require(!stepper.IsEnabled && !slider.IsEnabled && settings.PanelBackgroundStrength == 10, "Theme default lost the saved strength.");
        }
        finally { window.Close(); }
    }

    internal static void BoundedImages()
    {
        var decode=typeof(SettingsWindow).Assembly.GetType("StopwatchOverlay.Desktop.DesktopPageAppearance")!.GetMethod("DecodeBackground",BindingFlags.Static|BindingFlags.NonPublic);
        Require(decode!=null,"Background decoding does not bound both dimensions or avoid upscaling.");
        foreach(var size in new[]{new PixelSize(2,128),new PixelSize(128,2),new PixelSize(1,8192),new PixelSize(8192,1),new PixelSize(1600,1200)})
        {
            using var source=new WriteableBitmap(size,new Vector(96,96),Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.AlphaFormat.Premul);
            using var stream=new MemoryStream();source.Save(stream);stream.Position=0;
            using var result=(Bitmap)decode!.Invoke(null,[stream,".png"])!;
            Require(result.PixelSize.Width<=Math.Min(1024,size.Width)&&result.PixelSize.Height<=Math.Min(1024,size.Height),"Background decoder enlarged a narrow image or exceeded its cache bound.");
        }
        using var invalid=new MemoryStream(new byte[]{1,2,3});
        try{decode!.Invoke(null,[invalid,".png"]);throw new Exception("Invalid image was decoded.");}
        catch(TargetInvocationException error) when(error.InnerException is InvalidDataException){}
    }
    internal static void ProductionBackgroundLookup()
    {
        var configure=typeof(StopwatchOverlay.Desktop.App).GetMethod("ConfigureBackgroundValidation",BindingFlags.NonPublic|BindingFlags.Static);
        Require(configure!=null,"Production background validation still decodes full images to read dimensions.");
        var originalReader=AppBackgroundCatalog.ImageDimensionReader;var originalValidator=AppBackgroundCatalog.ImageValidator;
        string scratch=Path.Combine(Path.GetTempPath(),"stopwatch-background-lookup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(scratch);
        try
        {
            configure!.Invoke(null,null);
            byte[] header=new byte[32];new byte[]{137,80,78,71,13,10,26,10}.CopyTo(header,0);header[19]=2;header[23]=128;
            using(var metadata=new MemoryStream(header))Require(AppBackgroundCatalog.ImageDimensionReader!(metadata,".png")== (2,128),"Production dimension reader tried to decode pixel data.");
            bool rejected=false;
            try{using var invalid=new MemoryStream(header);AppBackgroundCatalog.ImageValidator!(invalid,".png");}
            catch(Exception error) when(AppBackgroundCatalog.IsExpectedImageBoundaryFailure(error)){rejected=true;}
            Require(rejected,"Import validation accepted header-only corrupt image data.");
            var reader=AppBackgroundCatalog.ImageDimensionReader!;int probes=0;
            AppBackgroundCatalog.ImageDimensionReader=(stream,extension)=>{probes++;return reader(stream,extension);};
            var settings=new AppSettings();
            for(int i=0;i<2;i++)
            {
                var item=new CustomAppBackground{Id=Guid.NewGuid().ToString("N"),DisplayName="Sample "+i};item.FileName="custom-"+item.Id+".png";
                using var source=new WriteableBitmap(new PixelSize(2,128),new Vector(96,96),Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.AlphaFormat.Premul);
                source.Save(Path.Combine(scratch,item.FileName));settings.CustomBackgrounds.Add(item);
            }
            var selected=typeof(AppBackgroundCatalog).GetMethod("GetSelectedChoice",BindingFlags.Public|BindingFlags.Static);
            Require(selected!=null,"There is no selected-only background lookup.");
            settings.PanelBackgroundId=AppBackgroundCatalog.FestiveChalk;selected!.Invoke(null,[settings,scratch]);Require(probes==0,"Choosing a built-in inspected unrelated custom files.");
            settings.PanelBackgroundId="custom:"+settings.CustomBackgrounds[0].Id;
            var choice=(AppBackgroundChoice)selected.Invoke(null,[settings,scratch])!;
            Require(choice.IsAvailable&&probes==1,"Selecting one image inspected the whole custom library.");
            using var file=File.OpenRead(choice.FilePath!);using var decoded=(Bitmap)Page("DecodeBackground",file,".png")!;
            Require(decoded.PixelSize==new PixelSize(2,128),"Production lookup enlarged the selected image.");
        }
        finally
        {
            AppBackgroundCatalog.ImageDimensionReader=originalReader;AppBackgroundCatalog.ImageValidator=originalValidator;
            foreach(string file in Directory.EnumerateFiles(scratch))File.Delete(file);Directory.Delete(scratch);
        }
    }
    internal static void CloseDuringScaleAdjustment()
    {
        var settings=new AppSettings{ThemeMode=AppThemeCatalog.Nika,UiScalePercent=90};Page("Initialize",settings);var window=Open(settings);
        try
        {
            Action completed=()=>Page("Apply",settings,true);
            typeof(SettingsWindow).GetEvent("SettingsInteractionCompleted",Hidden)!.GetAddMethod(true)!.Invoke(window,[completed]);
            typeof(SettingsWindow).GetMethod("BeginSliderInteraction",Hidden)!.Invoke(window,[window.FindControl<Slider>("UiScaleSlider")!]);
            settings.UiScalePercent=125;window.Close();
            Require(typeof(SettingsWindow).GetField("_appearanceController",Hidden)!.GetValue(window)==null&&typeof(SettingsWindow).GetField("_appearanceSnapshot",Hidden)!.GetValue(window)==null,"Closing during a scale change recreated the cleaned-up preview.");
        }
        finally{window.Close();typeof(SettingsWindow).GetMethod("ReleaseAppearancePreview",Hidden)!.Invoke(window,null);Page("Shutdown");}
    }
    internal static void PreviewIsolation()
    {
        var hotkey=new PreviewHotKey();var originalHotkey=PlatformServices.HotKey;PlatformServices.HotKey=hotkey;
        var opened=new List<Window>();using var watch=Window.WindowOpenedEvent.AddClassHandler<Window>((w,_)=>opened.Add(w));
        var window=Open();
        try
        {
            Require(opened.Count==1,"Application preview opened another native window.");
            Require(window.GetVisualDescendants().OfType<Image>().Any(i=>i.Name=="AppearanceApplicationImage"&&i.Source!=null),"Native application preview is missing.");
            Save(window,"application");
            var sample=(ControllerWindow)typeof(SettingsWindow).GetField("_appearanceController",Hidden)!.GetValue(window)!;
            Require(sample.FindControl<TextBlock>("ActiveWorkspaceTitle")!.Bounds.Width>0,"Native application preview omitted its timer content.");
            Require(sample.FindControl<ListBox>("TimerRailList")!.GetRealizedContainers().Count()==5,"Native application preview omitted its sample timers.");
            window.Width=840;window.Height=600;ClockOverlayChecks.Pump(40);
            var done=Find<Button>(window,"SettingsDone");double y=done.TranslatePoint(default,window)!.Value.Y;
            Save(window,"compact");
            Find<ScrollViewer>(window,"AppearanceCompactScroll").ScrollToEnd();ClockOverlayChecks.Pump(30);
            Require(done.TranslatePoint(default,window)!.Value.Y==y,"Appearance footer scrolls away.");
        }
        finally{window.Close();PlatformServices.HotKey=originalHotkey;Require(!hotkey.Disposed&&!hotkey.Unregistered,"Closing the preview disrupted live global shortcuts.");}
    }
    private sealed class PreviewHotKey:IHotKeyService
    {
        internal bool Disposed,Unregistered;
        public bool IsInCommandMode{get;set;}
        public bool RegisterHotKey(ShortcutAction action,uint modifiers,uint virtualKey)=>true;
        public void UnregisterHotKey(ShortcutAction action)=>Unregistered=true;
        public void UnregisterAll()=>Unregistered=true;
        public event EventHandler<ShortcutAction>? HotKeyPressed{add{}remove{}}
        public event EventHandler<uint>? CommandKeyPressed{add{}remove{}}
        public void Dispose()=>Disposed=true;
    }
}
