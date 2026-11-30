namespace Robbiblubber.Data.MongoDb.Shell;

using System.Collections.Concurrent;
using System.Reflection;



/// <summary>Shell methods implement this interface. A method is registered for a target type (for example
/// <see cref="MongoDbShellCollection"/>) or as a global function, see <see cref="MongoDbMethodAttribute"/>.</summary>
public interface IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// methods                                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Invokes the method.</summary>
	/// <param name="call">Call.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the result: a BSON value, a shell object (database, collection, cursor), a
	/// <see cref="MongoDbResult"/> or NULL.</returns>
	ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken);
}



/// <summary>This attribute registers a class implementing <see cref="IMongoDbMethod"/> as a shell method.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class MongoDbMethodAttribute: Attribute
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="targetType">Type of the object the method is called on (for example <see cref="MongoDbShellCollection"/>),
	/// NULL for global functions.</param>
	/// <param name="names">Method names.</param>
	public MongoDbMethodAttribute(Type? targetType, params string[] names)
	{
		TargetType = targetType;
		Names = names;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the target type, NULL for global functions.</summary>
	public Type? TargetType
	{
		get;
	}


	/// <summary>Gets the method names.</summary>
	public string[] Names
	{
		get;
	}
}



/// <summary>This class provides the registry of shell methods. The built-in methods are registered automatically; extensions
/// register theirs with <see cref="Discover(Assembly)"/> or <see cref="Register"/>. Method names are case-insensitive;
/// a registration replaces an existing method with the same target type and name.</summary>
public static class MongoDbMethods
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Methods by target type and lower-case name.</summary>
	private static readonly ConcurrentDictionary<(Type, string), (string Name, IMongoDbMethod Method)> _Methods = new();

	/// <summary>Global objects by name.</summary>
	private static readonly ConcurrentDictionary<string, Func<MongoDbExecutionContext, object?>> _Objects = new(StringComparer.Ordinal);



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Initializes the class.</summary>
	static MongoDbMethods()
	{
		Discover(typeof(MongoDbMethods).Assembly);
		RegisterObject("rs", m => new MongoDbShellReplicaSet(m));
		RegisterObject("sh", m => new MongoDbShellSharding(m));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the key type for a target type.</summary>
	/// <param name="targetType">Target type.</param>
	/// <returns>Returns the key type.</returns>
	private static Type _Key(Type? targetType)
	{
		return (targetType ?? typeof(void));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Registers a method.</summary>
	/// <param name="targetType">Target type, NULL for global functions.</param>
	/// <param name="name">Method name.</param>
	/// <param name="method">Method.</param>
	public static void Register(Type? targetType, string name, IMongoDbMethod method)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentNullException.ThrowIfNull(method);
		_Methods[(_Key(targetType), name.ToLowerInvariant())] = (name, method);
	}


	/// <summary>Registers a global object like <c>rs</c> or <c>sh</c>. Object names are case-sensitive; <c>db</c> cannot be
	/// replaced.</summary>
	/// <param name="name">Name.</param>
	/// <param name="factory">Function that creates the object for an execution.</param>
	public static void RegisterObject(string name, Func<MongoDbExecutionContext, object?> factory)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentNullException.ThrowIfNull(factory);
		if(name == "db") { throw new ArgumentException("db cannot be replaced.", nameof(name)); }
		_Objects[name] = factory;
	}


	/// <summary>Finds a global object.</summary>
	/// <param name="name">Name.</param>
	/// <returns>Returns the function that creates the object, or NULL if there is none.</returns>
	public static Func<MongoDbExecutionContext, object?>? FindObject(string name)
	{
		return (_Objects.TryGetValue(name, out Func<MongoDbExecutionContext, object?>? rval) ? rval : null);
	}


	/// <summary>Registers all classes of an assembly that have a <see cref="MongoDbMethodAttribute"/>.</summary>
	/// <param name="assembly">Assembly.</param>
	public static void Discover(Assembly assembly)
	{
		Type[] types;
		try
		{
			types = assembly.GetTypes();
		}
		catch(ReflectionTypeLoadException ex) { types = ex.Types.Where(m => m != null).ToArray()!; }
		Discover(types);
	}


	/// <summary>Registers all types that have a <see cref="MongoDbMethodAttribute"/>.</summary>
	/// <param name="types">Types.</param>
	/// <exception cref="InvalidOperationException">A type with the attribute does not implement <see cref="IMongoDbMethod"/>
	/// or has no parameterless constructor.</exception>
	public static void Discover(IEnumerable<Type> types)
	{
		foreach(Type i in types)
		{
			MongoDbMethodAttribute[] attrs = i.GetCustomAttributes<MongoDbMethodAttribute>(false).ToArray();
			if(attrs.Length == 0) { continue; }
			if(i.IsAbstract || (!typeof(IMongoDbMethod).IsAssignableFrom(i)))
			{
				throw new InvalidOperationException(i.FullName + " has a MongoDbMethodAttribute but is not a non-abstract IMongoDbMethod.");
			}

			IMongoDbMethod m = (IMongoDbMethod) (Activator.CreateInstance(i, nonPublic: true) ??
												 throw new InvalidOperationException("Cannot create " + i.FullName + "."));
			foreach(MongoDbMethodAttribute k in attrs)
			{
				foreach(string n in k.Names) { Register(k.TargetType, n, m); }
			}
		}
	}


	/// <summary>Finds a method.</summary>
	/// <param name="targetType">Type of the target object, NULL for global functions. Base types and interfaces are searched
	/// too.</param>
	/// <param name="name">Method name.</param>
	/// <returns>Returns the method, or NULL if there is none.</returns>
	public static IMongoDbMethod? Find(Type? targetType, string name)
	{
		string n = name.ToLowerInvariant();
		if(targetType == null) { return (_Methods.TryGetValue((typeof(void), n), out var g) ? g.Method : null); }

		for(Type? t = targetType; t != null; t = t.BaseType)
		{
			if(_Methods.TryGetValue((t, n), out var m)) { return m.Method; }
		}
		foreach(Type i in targetType.GetInterfaces())
		{
			if(_Methods.TryGetValue((i, n), out var m)) { return m.Method; }
		}
		return null;
	}


	/// <summary>Gets the names of the registered global objects (<c>rs</c>, <c>sh</c>, …), without <c>db</c>.</summary>
	/// <returns>Returns the names in alphabetical order.</returns>
	public static IReadOnlyList<string> GetObjectNames()
	{
		return _Objects.Keys.OrderBy(m => m, StringComparer.Ordinal).ToList();
	}


	/// <summary>Gets the names of the methods available for a target type.</summary>
	/// <param name="targetType">Target type, NULL for global functions.</param>
	/// <returns>Returns the method names, sorted.</returns>
	public static IReadOnlyList<string> GetNames(Type? targetType)
	{
		HashSet<Type> types = new();
		if(targetType == null) { types.Add(typeof(void)); }
		else
		{
			for(Type? t = targetType; t != null; t = t.BaseType) { types.Add(t); }
			foreach(Type i in targetType.GetInterfaces()) { types.Add(i); }
		}
		return _Methods.Where(m => types.Contains(m.Key.Item1)).Select(m => m.Value.Name).Distinct(StringComparer.OrdinalIgnoreCase)
					   .OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
	}
}
