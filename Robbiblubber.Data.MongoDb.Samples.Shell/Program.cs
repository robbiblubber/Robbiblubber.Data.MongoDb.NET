namespace Robbiblubber.Data.MongoDb.Samples.Shell;



/// <summary>This class contains the entry point of the sample shell.</summary>
public static class Program
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runs the shell.</summary>
	/// <param name="args">Arguments: optional connection string.</param>
	/// <returns>Returns the exit code.</returns>
	public static async Task<int> Main(string[] args)
	{
		string cs = ((args.Length > 0) ? string.Join(" ", args) : (Environment.GetEnvironmentVariable("RQOON_TEST_MONGODB") ?? "mongodb://localhost:27017"));
		MongoShell shell = new();
		return await shell.RunAsync(cs, Console.In, Console.Out);
	}
}
