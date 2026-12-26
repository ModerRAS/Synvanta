using System.Text;
using Synvanta.Automation.Host;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
return await HostCli.RunAsync(args);
