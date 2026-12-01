using System.Windows;
using System.Windows.Markup;

namespace HomeShelves
{
    // Thin, theme-coloured scrollbars for the Home page only.
    internal static class Styles
    {
        private const string ThumbTemplate = @"
            <Thumb>
                <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                        <Border x:Name='Bar' CornerRadius='3' Margin='1' Opacity='0.35' Background='{DynamicResource TextBrushDarker}' />
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='Bar' Property='Opacity' Value='0.8' />
                            </Trigger>
                            <Trigger Property='IsDragging' Value='True'>
                                <Setter TargetName='Bar' Property='Opacity' Value='0.9' />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Thumb.Template>
            </Thumb>";

        private const string ScrollBarXaml = @"
<Style TargetType='ScrollBar'
       xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
    <Setter Property='Background' Value='Transparent' />
    <Setter Property='Width' Value='8' />
    <Setter Property='MinWidth' Value='8' />
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
                <Track x:Name='PART_Track' IsDirectionReversed='True'>
                    <Track.Thumb>" + ThumbTemplate + @"</Track.Thumb>
                </Track>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
    <Style.Triggers>
        <Trigger Property='Orientation' Value='Horizontal'>
            <Setter Property='Width' Value='Auto' />
            <Setter Property='MinWidth' Value='0' />
            <Setter Property='Height' Value='8' />
            <Setter Property='MinHeight' Value='8' />
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ScrollBar'>
                        <Track x:Name='PART_Track' IsDirectionReversed='False'>
                            <Track.Thumb>" + ThumbTemplate + @"</Track.Thumb>
                        </Track>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Trigger>
    </Style.Triggers>
</Style>";

        private static Style _scrollBar;

        public static Style ScrollBar => _scrollBar ?? (_scrollBar = (Style)XamlReader.Parse(ScrollBarXaml));
    }
}
