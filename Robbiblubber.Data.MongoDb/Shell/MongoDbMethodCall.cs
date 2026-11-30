namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;



/// <summary>This class represents a call of a shell method.</summary>
public sealed class MongoDbMethodCall
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="target">Target object, NULL for global functions.</param>
	/// <param name="name">Method name as written.</param>
	/// <param name="arguments">Arguments.</param>
	/// <param name="isNew">Determines if the call is a construction with <c>new</c>.</param>
	/// <param name="line">Line (1-based, 0 if unknown).</param>
	/// <param name="column">Column (1-based, 0 if unknown).</param>
	public MongoDbMethodCall(MongoDbExecutionContext context, object? target, string name, IReadOnlyList<BsonValue> arguments, bool isNew = false,
							 int line = 0, int column = 0)
	{
		Context = context;
		Target = target;
		Name = name;
		Arguments = arguments;
		IsNew = isNew;
		Line = line;
		Column = column;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}


	/// <summary>Gets the target object, NULL for global functions.</summary>
	public object? Target
	{
		get;
	}


	/// <summary>Gets the method name as written.</summary>
	public string Name
	{
		get;
	}


	/// <summary>Gets the arguments.</summary>
	public IReadOnlyList<BsonValue> Arguments
	{
		get;
	}


	/// <summary>Gets if the call is a construction with <c>new</c>.</summary>
	public bool IsNew
	{
		get;
	}


	/// <summary>Gets the line of the call (1-based, 0 if unknown).</summary>
	public int Line
	{
		get;
	}


	/// <summary>Gets the column of the call (1-based, 0 if unknown).</summary>
	public int Column
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates an exception for this call.</summary>
	/// <param name="message">Message.</param>
	/// <returns>Returns the exception.</returns>
	public MongoDbException Error(string message)
	{
		return new MongoDbException(Name + "(): " + message)._At(Line, Column);
	}


	/// <summary>Gets the target object.</summary>
	/// <typeparam name="T">Target type.</typeparam>
	/// <returns>Returns the target.</returns>
	/// <exception cref="MongoDbException">The target has another type.</exception>
	public T GetTarget<T>() where T: class
	{
		return ((Target as T) ?? throw Error("Invalid target."));
	}


	/// <summary>Checks the number of arguments.</summary>
	/// <param name="min">Minimum number.</param>
	/// <param name="max">Maximum number.</param>
	/// <exception cref="MongoDbException">The number of arguments is out of range.</exception>
	public void CheckArguments(int min, int max)
	{
		if(Arguments.Count < min)
		{
			throw Error((min == 1) ? "Missing argument." : ("At least " + min + " arguments expected."));
		}
		if(Arguments.Count > max)
		{
			throw Error((max == 0) ? "No arguments expected." : ("At most " + max + " argument" + ((max == 1) ? "" : "s") + " expected."));
		}
	}


	/// <summary>Gets an argument.</summary>
	/// <param name="index">Index.</param>
	/// <returns>Returns the argument, or NULL if it is missing or undefined.</returns>
	public BsonValue? GetValue(int index)
	{
		if(index >= Arguments.Count) { return null; }
		BsonValue rval = Arguments[index];
		return (rval.IsBsonUndefined ? null : rval);
	}


	/// <summary>Gets a document argument.</summary>
	/// <param name="index">Index.</param>
	/// <param name="name">Argument name for error messages.</param>
	/// <returns>Returns the document, or NULL if the argument is missing, undefined or null.</returns>
	/// <exception cref="MongoDbException">The argument is not a document.</exception>
	public BsonDocument? GetDocument(int index, string name = "argument")
	{
		BsonValue? v = GetValue(index);
		if((v == null) || v.IsBsonNull) { return null; }
		if(v is BsonDocument rval) { return rval; }
		throw Error("The " + name + " must be a document, not " + _Values._GetTypeName(v.BsonType) + ".");
	}


	/// <summary>Gets a required document argument.</summary>
	/// <param name="index">Index.</param>
	/// <param name="name">Argument name for error messages.</param>
	/// <returns>Returns the document.</returns>
	/// <exception cref="MongoDbException">The argument is missing or not a document.</exception>
	public BsonDocument GetRequiredDocument(int index, string name = "argument")
	{
		return (GetDocument(index, name) ?? throw Error("The " + name + " is missing."));
	}


	/// <summary>Gets a required string argument.</summary>
	/// <param name="index">Index.</param>
	/// <param name="name">Argument name for error messages.</param>
	/// <returns>Returns the string.</returns>
	/// <exception cref="MongoDbException">The argument is missing or not a string.</exception>
	public string GetRequiredString(int index, string name = "argument")
	{
		BsonValue? v = GetValue(index);
		if(v == null) { throw Error("The " + name + " is missing."); }
		if(v is BsonString s) { return s.Value; }
		throw Error("The " + name + " must be a string, not " + _Values._GetTypeName(v.BsonType) + ".");
	}


	/// <summary>Gets an array argument.</summary>
	/// <param name="index">Index.</param>
	/// <param name="name">Argument name for error messages.</param>
	/// <returns>Returns the array, or NULL if the argument is missing.</returns>
	/// <exception cref="MongoDbException">The argument is not an array.</exception>
	public BsonArray? GetArray(int index, string name = "argument")
	{
		BsonValue? v = GetValue(index);
		if((v == null) || v.IsBsonNull) { return null; }
		if(v is BsonArray rval) { return rval; }
		throw Error("The " + name + " must be an array, not " + _Values._GetTypeName(v.BsonType) + ".");
	}


	/// <summary>Converts a value to an integer.</summary>
	/// <param name="value">Value.</param>
	/// <param name="name">Name for error messages.</param>
	/// <returns>Returns the integer.</returns>
	/// <exception cref="MongoDbException">The value is not an integral number.</exception>
	public long ToInteger(BsonValue value, string name = "argument")
	{
		if(value.IsNumeric)
		{
			double d = value.ToDouble();
			if((Math.Floor(d) == d) && (!double.IsInfinity(d))) { return value.ToInt64(); }
		}
		throw Error("The " + name + " must be an integer.");
	}


	/// <summary>Converts a value to a Boolean.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the Boolean value (truthiness like JavaScript for numbers).</returns>
	public bool ToBoolean(BsonValue value)
	{
		if(value.IsBoolean) { return value.AsBoolean; }
		if(value.IsNumeric) { return (value.ToDouble() != 0); }
		return (!(value.IsBsonNull || value.IsBsonUndefined));
	}
}
