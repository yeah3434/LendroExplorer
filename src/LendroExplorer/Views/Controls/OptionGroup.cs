using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views.Controls;

public sealed class OptionGroup : ItemsControl
{
    public static readonly DependencyProperty SelectedValueProperty = DependencyProperty.Register(
        nameof(SelectedValue), typeof(object), typeof(OptionGroup), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedValueChanged));

    public static readonly DependencyProperty ItemStyleProperty = DependencyProperty.Register(
        nameof(ItemStyle), typeof(Style), typeof(OptionGroup), new PropertyMetadata(null));

    private readonly string _groupName = "OptionGroup" + Guid.NewGuid().ToString("N");
    private bool _updating;

    public object? SelectedValue
    {
        get => GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    public Style? ItemStyle
    {
        get => (Style?)GetValue(ItemStyleProperty);
        set => SetValue(ItemStyleProperty, value);
    }

    protected override DependencyObject GetContainerForItemOverride() => new RadioButton();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is RadioButton;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not RadioButton radio || item is not OptionItem option)
        {
            return;
        }

        radio.GroupName = _groupName;
        if (ItemStyle is not null)
        {
            radio.Style = ItemStyle;
        }

        if (ItemTemplate is null)
        {
            radio.SetBinding(ContentControl.ContentProperty, new Binding(nameof(OptionItem.Title)) { Source = option });
        }

        radio.SetBinding(ToolTipProperty, new Binding(nameof(OptionItem.Detail)) { Source = option });
        radio.IsChecked = Equals(option.Value, SelectedValue);
        radio.Checked -= OnRadioChecked;
        radio.Checked += OnRadioChecked;
        System.Windows.Automation.AutomationProperties.SetName(radio, option.Title);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is RadioButton radio)
        {
            radio.Checked -= OnRadioChecked;
        }

        base.ClearContainerForItemOverride(element, item);
    }

    private static void OnSelectedValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((OptionGroup)d).SyncChecks();
    }

    private void OnRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_updating || sender is not RadioButton { DataContext: OptionItem option })
        {
            return;
        }

        SelectedValue = option.Value;
    }

    private void SyncChecks()
    {
        _updating = true;
        foreach (var item in Items)
        {
            if (item is OptionItem option && ItemContainerGenerator.ContainerFromItem(item) is RadioButton radio)
            {
                radio.IsChecked = Equals(option.Value, SelectedValue);
            }
        }

        _updating = false;
    }
}
