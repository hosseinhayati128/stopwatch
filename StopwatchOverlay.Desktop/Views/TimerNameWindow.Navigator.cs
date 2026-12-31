using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using StopwatchOverlay.Desktop.Controls;

namespace StopwatchOverlay.Desktop.Views;

public partial class TimerNameWindow
{
    private ListBox? _projectList;
    private RadioButton? _chooseTab, _newTab;
    private TextBlock? _navigatorHint;
    private StopwatchFrameSurface? _chooserFrame;
    private static readonly IBrush SelectionTint = Brush.Parse("#55FFF1C5"), Teal = Brush.Parse("#1C655D");

    private void ApplyNavigatorLayout()
    {
        if (_theme != AppThemeCatalog.Nika) return;
        Resources["PrimaryTextBrush"] = ClockPickerPresentation.Navy;
        Resources["SecondaryTextBrush"] = ClockPickerPresentation.Muted;
        Resources["DangerTextBrush"] = Brush.Parse("#8F3328");
        Resources["SurfaceRaisedBrush"] = Brush.Parse("#F7E8C7");
        Resources["BorderBrush"] = ClockPickerPresentation.Rule;
        FontFamily = ClockPickerPresentation.Body;
        Foreground = ClockPickerPresentation.Navy;
        FontSize = 12;
        Width = MinWidth = 535;
        MaxHeight = double.PositiveInfinity;
        SizeToContent = SizeToContent.Manual;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Content = null;
        ChooserScroll.Content = null;
        ChooserSurface.Child = null;
        ChooserBody.Children.Clear();
        ChooserActions.Children.Clear();
        ChooserBody.Margin = new(0);
        NavigatorFormStyles.Apply(this);

        HeadingText.Classes.Clear();
        HeadingText.Text = _isCreatingTimer ? "New timer" : "Choose project";
        bool pixelHeading = _pixel && !_isCreatingTimer;
        HeadingText.FontFamily = StopwatchTypography.Resolve(pixelHeading ? "pixel-voyage" : "navigator-bold").NameFont;
        HeadingText.FontWeight = pixelHeading ? FontWeight.Normal : FontWeight.Bold;
        HeadingText.FontSize = pixelHeading ? 19 : 29;
        HeadingText.HorizontalAlignment = HorizontalAlignment.Left;
        HeadingText.Foreground = ClockPickerPresentation.Navy;
        var title = new StackPanel { Background = Brushes.Transparent, Children = { HeadingText } };
        if (!_isCreatingTimer)
        {
            DescriptionText.Text = "Current timer: " + (_currentName.Length == 0 ? "Unnamed" : _currentName);
            DescriptionText.TextWrapping = TextWrapping.NoWrap;
            DescriptionText.TextTrimming = TextTrimming.CharacterEllipsis;
            DescriptionText.FontSize = 12;
            DescriptionText.Margin = new(0, 2, 0, 0);
            ToolTip.SetTip(DescriptionText, DescriptionText.Text);
            title.Children.Add(DescriptionText);
        }
        title.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { BeginMoveDrag(e); e.Handled = true; } };
        var close = new Button { Name="ChooserClose", Width=28, Height=28, Padding=new(0), VerticalAlignment=VerticalAlignment.Top,
            Content=new Avalonia.Controls.Shapes.Path { Width=16, Height=16, Data=Geometry.Parse("M2,2 L14,14 M14,2 L2,14"),
                Stroke=ClockPickerPresentation.Navy, StrokeThickness=2, StrokeLineCap=PenLineCap.Round } };
        NavigatorFormStyles.StyleButton(close);
        close.BorderThickness = new(0);
        close.Click += (_, _) => Close(false);
        AutomationProperties.SetName(close, "Close project chooser");
        ToolTip.SetTip(close, "Cancel and close");
        var header = new Grid { ColumnDefinitions=new("*,32"), Children={ title,close } };
        Grid.SetColumn(close,1);

        _chooseTab = MakeTab("Choose project", false);
        _newTab = MakeTab("New project", true);
        var tabs = new Border { BorderBrush=ClockPickerPresentation.Rule, BorderThickness=new(0,0,0,1),
            Child=new StackPanel { Orientation=Orientation.Horizontal, Children={ _chooseTab,_newTab } } };
        _projectList = MakeProjectList();

        ProjectDraftLabel.Text = "Project name";
        CategoryDraftLabel.Text = "Category name";
        CategoryLabel.Text = "Category";
        ScoreLabel.Text = "Score per hour";
        foreach (var label in new[]{ ProjectDraftLabel,CategoryDraftLabel,CategoryLabel,ScoreLabel })
        {
            label.FontSize = 12;
            label.Foreground = ClockPickerPresentation.Navy;
        }
        foreach (var field in new TemplatedControl[]{ CategorySelector,NewProjectBox,NewCategoryBox,ScorePerHourBox })
        {
            field.Classes.Add("editorField"); field.Height=38; field.MinHeight=0;
            field.FontSize=13; field.FontFamily=ClockPickerPresentation.Body; field.Padding=new(10,5);
        }
        // Use light-surface chevrons in the native category and score templates.
        foreach (var field in new TemplatedControl[]{ CategorySelector,ScorePerHourBox })
            field.Styles.Add(new Style(s => s.OfType<PathIcon>()) { Setters={ new Setter(TemplatedControl.ForegroundProperty, ClockPickerPresentation.Navy) } });
        AutoTextDirection.Attach(NewProjectBox);
        AutoTextDirection.Attach(NewCategoryBox);
        foreach (var panel in new[]{ NewProjectPanel,NewCategoryPanel })
        {
            panel.Resources["SurfaceRaisedBrush"] = Brushes.Transparent;
            panel.Background=Brushes.Transparent; panel.BorderThickness=new(0); panel.Padding=new(0); panel.Margin=new(0,12,0,0);
        }
        ValidationText.TextWrapping = CategoryValidationText.TextWrapping = TextWrapping.Wrap;
        NewProjectBox.TextChanged += (_, _) => ValidationText.IsVisible=false;
        NewCategoryBox.TextChanged += (_, _) => CategoryValidationText.IsVisible=false;
        ValidationText.PropertyChanged += (_,e) => { if(e.Property==IsVisibleProperty) NewProjectBox.Classes.Set("invalidTime",ValidationText.IsVisible); };
        CategoryValidationText.PropertyChanged += (_,e) => { if(e.Property==IsVisibleProperty) NewCategoryBox.Classes.Set("invalidTime",CategoryValidationText.IsVisible); };
        foreach (var button in new[]{ AddCategoryButton,CancelButton,SaveButton })
        {
            NavigatorFormStyles.StyleButton(button,button==SaveButton);
            button.Height=38; button.FontSize=12; button.Padding=new(10,0);
            if (_pixel && button!=AddCategoryButton) button.Classes.Add("pixelAction");
        }
        AddCategoryButton.Width=62; CancelButton.Width=82; SaveButton.Width=132;
        AutomationProperties.SetName(AddCategoryButton,"New category or back to category list");
        AutomationProperties.SetName(CategorySelector,"Category");
        AutomationProperties.SetName(NewProjectBox,"New project name");
        AutomationProperties.SetName(NewCategoryBox,"New category name");
        AutomationProperties.SetName(ScorePerHourBox,"Score per hour");
        CategoryRow.ColumnDefinitions=new("*,118"); CategoryRow.Margin=new(0,16,0,0);
        ((Control)CategoryRow.Children[0]).Margin=new(0,0,16,0);
        ScoreSuffix.IsVisible=false;
        ChooserBody.Children.Add(_projectList);
        ChooserBody.Children.Add(NewProjectPanel);
        ChooserBody.Children.Add(CategoryRow);
        ChooserBody.Children.Add(NewCategoryPanel);
        ChooserScroll.Content=ChooserBody;
        _navigatorHint=new TextBlock{FontSize=10,Foreground=ClockPickerPresentation.Muted,VerticalAlignment=VerticalAlignment.Center};
        var actions=new Grid {ColumnDefinitions=new("*,Auto,8,Auto"), Margin=new(0,10,0,0), Children={ _navigatorHint,CancelButton,SaveButton }};
        Grid.SetColumn(CancelButton,1); Grid.SetColumn(SaveButton,3);
        var footer=new Border{BorderBrush=ClockPickerPresentation.Rule,BorderThickness=new(0,1,0,0),Child=actions};
        var layout=new Grid{RowDefinitions=new("Auto,10,Auto,*,Auto"),Children={header,tabs,ChooserScroll,footer}};
        Grid.SetRow(tabs,2); Grid.SetRow(ChooserScroll,3); Grid.SetRow(footer,4);
        _chooserFrame=new StopwatchFrameSurface{ArtworkScale=.16,Padding=new(10),Background=Brush.Parse("#EBD3A5"),Child=layout};
        Content=_chooserFrame;
        SizeChanged += (_,_) => FitFrameToClient();
        UpdateNavigatorDrafts();
        Opened += (_,_) => UpdateNavigatorDrafts();
        PointerPressed += (_,e) =>
        {
            var p=e.GetPosition(this);
            if(e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && p.X>=Bounds.Width-18 && p.Y>=Bounds.Height-18)
            { BeginResizeDrag(WindowEdge.SouthEast,e); e.Handled=true; }
        };
    }

    private RadioButton MakeTab(string caption, bool draft)
    {
        var tab=new RadioButton { Name=draft?"NewProjectTab":"ChooseProjectTab", GroupName="ProjectSource", Content=caption,
            MinHeight=34, Margin=new(0,0,17,0), FontSize=13 };
        tab.Template=new FuncControlTemplate<RadioButton>((button,scope)=>
        {
            var text=new ContentPresenter {VerticalContentAlignment=VerticalAlignment.Center,Background=Brushes.Transparent};
            text.Bind(ContentPresenter.ContentProperty,new TemplateBinding(ContentControl.ContentProperty),BindingPriority.Template);
            var mark=new Border {Height=_pixel?3:2,Background=Teal,VerticalAlignment=VerticalAlignment.Bottom};
            mark.Bind(IsVisibleProperty,new Binding("IsChecked"){Source=button});
            return new Grid {Background=Brushes.Transparent,Children={text,mark}};
        });
        tab.Styles.Add(new Style(s=>s.OfType<RadioButton>()) {Setters={
            new Setter(TemplatedControl.ForegroundProperty,ClockPickerPresentation.Muted)}});
        tab.Styles.Add(new Style(s=>s.OfType<RadioButton>().Class(":checked")) {Setters={
            new Setter(TemplatedControl.ForegroundProperty,ClockPickerPresentation.Navy),new Setter(TemplatedControl.FontWeightProperty,FontWeight.Bold)}});
        tab.IsCheckedChanged += (_,_) => { if(tab.IsChecked==true && draft!=_isAddingProject) ShowNewProjectEditor(draft); };
        return tab;
    }

    private ListBox MakeProjectList()
    {
        ((ComboBoxItem)ProjectSelector.Items[0]!).Content="No project";
        var list=new ListBox {Name="NavigatorProjects",MaxHeight=136,Padding=new(0),BorderThickness=new(0),Background=Brushes.Transparent,
            ItemsSource=ProjectSelector.Items.Cast<ComboBoxItem>().Select(item=>(string)item.Content!).ToArray()};
        AutomationProperties.SetName(list,"Project");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.Bind(SelectingItemsControl.SelectedIndexProperty,new Binding("SelectedIndex"){Source=ProjectSelector,Mode=BindingMode.TwoWay});
        var tickGeometry=Geometry.Parse(_pixel?"M1,5 H4 V8 H7 V5 H10 V2 H13":"M1,5 L5,9 L13,1");
        list.Styles.Add(new Style(s=>s.OfType<ListBoxItem>()){Setters={
            new Setter(Layoutable.MinHeightProperty,0d),new Setter(Layoutable.MarginProperty,new Thickness(0)),
            new Setter(TemplatedControl.BackgroundProperty,Brushes.Transparent),
            new Setter(TemplatedControl.TemplateProperty,new FuncControlTemplate<ListBoxItem>((item,scope)=>
            {
                var label=new TextBlock { Margin=new(8,0,4,0),VerticalAlignment=VerticalAlignment.Center,
                    FontFamily=_pixel?ClockPickerPresentation.Body:StopwatchTypography.Resolve("navigator-bold").NameFont,
                    FontWeight=_pixel?FontWeight.Medium:FontWeight.SemiBold,FontSize=_pixel?14:16,Foreground=ClockPickerPresentation.Navy,
                    TextTrimming=TextTrimming.CharacterEllipsis };
                label.Bind(TextBlock.TextProperty,new Binding("Content"){Source=item});
                item.Bind(ToolTip.TipProperty,new Binding("Content"){Source=item});
                var tick=new Avalonia.Controls.Shapes.Path { Data=tickGeometry,Stroke=Teal,StrokeThickness=2,VerticalAlignment=VerticalAlignment.Center };
                tick.Bind(IsVisibleProperty,item.GetObservable(ListBoxItem.IsSelectedProperty));
                var row=new Grid{Height=32,ColumnDefinitions=new("*,22"),Children={label,tick}};
                row.Bind(Panel.BackgroundProperty,item.GetObservable(ListBoxItem.BackgroundProperty));
                Grid.SetColumn(tick,1);
                return new Border{BorderThickness=new(0,0,0,1),BorderBrush=ClockPickerPresentation.Rule,Child=row};
            }))}});
        list.Styles.Add(new Style(s=>s.OfType<ListBoxItem>().Class(":pointerover")){Setters={new Setter(TemplatedControl.BackgroundProperty,Brush.Parse("#28FFFAE8"))}});
        list.Styles.Add(new Style(s=>s.OfType<ListBoxItem>().Class(":selected")){Setters={new Setter(TemplatedControl.BackgroundProperty,SelectionTint)}});
        return list;
    }

    private void FocusProjectSelector()
    {
        if (_projectList is not { } list) { ProjectSelector.Focus(); return; }
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible || !list.IsVisible) return;
            list.ScrollIntoView(list.SelectedIndex);
            if (list.ContainerFromIndex(list.SelectedIndex) is Control item) item.Focus();
            else list.Focus();
        },DispatcherPriority.Loaded);
    }

    private void UpdateNavigatorDrafts()
    {
        if (_navigatorHint == null) return;
        _projectList!.IsVisible = !_isAddingProject;
        _chooseTab!.IsChecked = !_isAddingProject;
        _newTab!.IsChecked = _isAddingProject;
        AddCategoryButton.Content = _isAddingCategory ? "Back" : "New…";
        _navigatorHint.Text = $"Enter {(_isCreatingTimer?"create":"apply")}  ·  Esc {(_isAddingProject||_isAddingCategory?"back":"close")}";
        FitProjectChooser(1);
    }

    internal void FitProjectChooser(double ratio)
    {
        if (_chooserFrame == null) return;
        double z=DesktopPageAppearance.Scale(this);
        var screen=Screens.ScreenFromWindow(this);
        double availableWidth=screen?.WorkingArea.Width/RenderScaling ?? double.PositiveInfinity;
        double availableHeight=screen?.WorkingArea.Height/RenderScaling ?? double.PositiveInfinity;
        MinWidth=Math.Min(535*z,availableWidth);
        MinHeight=Math.Min(280*z,availableHeight);
        Width=Math.Clamp(Width*ratio,MinWidth,availableWidth);
        double logicalHeight=(_isAddingProject?355:416)+(_isAddingCategory?94:0)+(_isCreatingTimer?0:24);
        Height=Math.Clamp(logicalHeight*z,MinHeight,availableHeight);
        if(IsVisible && screen!=null)
        {
            var area=screen.WorkingArea;
            Position=new PixelPoint(Math.Clamp(Position.X,area.X,Math.Max(area.X,area.Right-(int)Math.Ceiling(Width*RenderScaling))),
                Math.Clamp(Position.Y,area.Y,Math.Max(area.Y,area.Bottom-(int)Math.Ceiling(Height*RenderScaling))));
        }
    }

    private void FitFrameToClient()
    {
        if (_chooserFrame == null || ClientSize.Width<=0 || ClientSize.Height<=0) return;
        double z=DesktopPageAppearance.Scale(this);
        _chooserFrame.Width=ClientSize.Width/z;
        _chooserFrame.Height=ClientSize.Height/z;
    }
}
