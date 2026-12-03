using System.Text;
using CommandDotNet;

Console.OutputEncoding = new UTF8Encoding(
    encoderShouldEmitUTF8Identifier: false);

var appSettings = new AppSettings();
appSettings.ArgumentTypeDescriptors.Add(new CvOutputFormatTypeDescriptor());
appSettings.ArgumentTypeDescriptors.Add(new QueryOutputFormatTypeDescriptor());
appSettings.ArgumentTypeDescriptors.Add(new ExperienceTypeDescriptor());

return await new AppRunner<CvGenerationCommand>(appSettings)
    .UseDefaultMiddleware()
    .RunAsync(args);
