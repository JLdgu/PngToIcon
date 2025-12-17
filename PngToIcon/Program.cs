using Serilog;
using Serilog.Sinks.SystemConsole.Themes;

using System.CommandLine;
using System.CommandLine.Parsing;

namespace PngToIcon;

public sealed class Program
{
    private static Task<int> Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .Enrich.FromLogContext()
            .WriteTo.Console(theme: AnsiConsoleTheme.Sixteen)
            .MinimumLevel.Debug()
            .CreateLogger();
        try
        {
            RootCommand rootCommand = BuildCommandLine();
            return rootCommand.Parse(args).InvokeAsync();
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    public static RootCommand BuildCommandLine()
    {
        RootCommand rootCommand = new("A console app to convert PNG files to ICO format optionally changing colors.");

        Option<FileInfo> inputPng = new("input", "-i")
        {
            Description = "The full path to the input PNG file",
            Required = true
        };
        inputPng.AcceptExistingOnly();
        rootCommand.Add(inputPng);

        Option<string> fromColor = new Option<string>("from", "-f")
            .AcceptOnlyFromAmong("blue", "cyan", "green", "magenta", "orange", "pink", "purple", "yellow");
        fromColor.Description = "A color shade to convert from";
        rootCommand.Add(fromColor);

        Option<string> toColor = new Option<string>("to", "-t")
            .AcceptOnlyFromAmong("blue", "cyan", "green", "magenta", "orange", "pink", "purple", "yellow");
        fromColor.Description = "A color shade to convert from";
        rootCommand.Add(toColor);

        /*
         Main HSL color ranges (approximate hues in degrees):

         - Red:       345° - 15°  (wraps around 360 -> 0)
         - Orange:     15° - 45°
         - Yellow:     45° - 75°
         - Green:      75° - 165°  (includes lime -> pure green)
         - Cyan:      165° - 195°
         - Blue:      195° - 255°
         - Purple:    255° - 285°
         - Magenta:   285° - 330°
         - Pink/Rose: 330° - 345°
         */

        rootCommand.SetAction((ParseResult parseResult) =>
        {
            FileInfo? input = parseResult.CommandResult.GetValue(inputPng);
            string? from = parseResult.CommandResult.GetValue(fromColor);
            string? to = parseResult.CommandResult.GetValue(toColor);

            if (from is not null && to is null)
            {
                Log.Error("Both --from and --to options must be specified together.");
            }

            ArgumentNullException.ThrowIfNull(input);
            Convert.Execute(input,from,to);
        });


        return rootCommand;
    }
}