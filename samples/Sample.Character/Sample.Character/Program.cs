using Isopixel.Runtime;
using Sample.Character;

var rest = new List<string>();
var host = HostOptions.Parse(args, rest);
var options = SampleOptions.Parse(rest);
// Automation runs (--tour, --scenario) are hermetic and repeatable: no splash, fixed frame step, no live input.
if (options.Automation)
    host = host with { NoSplash = true, FixedStep = true, Automation = true };

if (options.Menu)
    return GameHost.Run(new MenuGame(options), host);
if (options.Builder)
    return GameHost.Run(new BuilderGame(options), host with { Title = "Isopixel builder" });
return GameHost.Run(new CharacterGame(options), host);
