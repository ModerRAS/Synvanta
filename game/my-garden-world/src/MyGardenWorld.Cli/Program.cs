using System.Text;
using MyGardenWorld.Host.Diagnostics;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
return OfflineCommandLine.Run(args, Console.Out, Console.Error);
