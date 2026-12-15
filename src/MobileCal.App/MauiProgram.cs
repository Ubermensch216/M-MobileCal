using MobileCal.App.Controls;

namespace MobileCal.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
            .ConfigureMauiHandlers(handlers => handlers.AddHandler<SwipeContainer, SwipeContainerHandler>())
            .ConfigureFonts(fonts => fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold"));
        return builder.Build();
    }
}
