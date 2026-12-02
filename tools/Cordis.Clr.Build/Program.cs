if (args.Length != 10)
    throw new ArgumentException(
        "Expected project, declaration, configuration, framework, runtime, package ID, version, assembly filename, input list, and operation.");
var result = LocalOutput.Run(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], args[8], args[9]);
if (result is not null)
    Console.WriteLine(result);
