namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;



/// <summary>This class is the base class for syntax tree nodes.</summary>
internal abstract class _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">First token of the node.</param>
	protected _Node(_Token token)
	{
		Line = token.Line;
		Column = token.Column;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the line (1-based).</summary>
	public int Line
	{
		get;
	}


	/// <summary>Gets the column (1-based).</summary>
	public int Column
	{
		get;
	}
}



/// <summary>This class represents a literal value.</summary>
internal sealed class _LiteralNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	/// <param name="value">Value.</param>
	public _LiteralNode(_Token token, BsonValue value): base(token)
	{
		Value = value;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the value.</summary>
	public BsonValue Value
	{
		get;
	}
}



/// <summary>This class represents a parameter reference (<c>@name</c>).</summary>
internal sealed class _ParameterNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	public _ParameterNode(_Token token): base(token)
	{
		Name = token.Text;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the parameter name.</summary>
	public string Name
	{
		get;
	}
}



/// <summary>This class represents an identifier.</summary>
internal sealed class _IdentifierNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	public _IdentifierNode(_Token token): base(token)
	{
		Name = token.Text;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the name.</summary>
	public string Name
	{
		get;
	}
}



/// <summary>This class represents a member access (<c>a.b</c>, <c>a["b"]</c>).</summary>
internal sealed class _MemberNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token of the member name.</param>
	/// <param name="target">Target.</param>
	/// <param name="name">Member name, NULL for computed members.</param>
	/// <param name="index">Index expression for computed members.</param>
	public _MemberNode(_Token token, _Node target, string? name, _Node? index): base(token)
	{
		Target = target;
		Name = name;
		Index = index;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the target.</summary>
	public _Node Target
	{
		get;
	}


	/// <summary>Gets the member name, NULL for computed members.</summary>
	public string? Name
	{
		get;
	}


	/// <summary>Gets the index expression of computed members.</summary>
	public _Node? Index
	{
		get;
	}
}



/// <summary>This class represents a call (<c>f(…)</c>, <c>a.f(…)</c>, <c>new F(…)</c>).</summary>
internal sealed class _CallNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	/// <param name="callee">Callee.</param>
	/// <param name="arguments">Arguments.</param>
	/// <param name="isNew">Determines if the call is a construction with <c>new</c>.</param>
	public _CallNode(_Token token, _Node callee, List<_Node> arguments, bool isNew): base(token)
	{
		Callee = callee;
		Arguments = arguments;
		IsNew = isNew;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the callee.</summary>
	public _Node Callee
	{
		get;
	}


	/// <summary>Gets the arguments.</summary>
	public List<_Node> Arguments
	{
		get;
	}


	/// <summary>Gets if the call is a construction with <c>new</c>.</summary>
	public bool IsNew
	{
		get;
	}
}



/// <summary>This class represents an object literal.</summary>
internal sealed class _ObjectNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	public _ObjectNode(_Token token): base(token)
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the properties.</summary>
	public List<KeyValuePair<string, _Node>> Properties
	{
		get;
	} = new();
}



/// <summary>This class represents an array literal.</summary>
internal sealed class _ArrayNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	public _ArrayNode(_Token token): base(token)
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the elements.</summary>
	public List<_Node> Elements
	{
		get;
	} = new();
}



/// <summary>This class represents a negation (<c>-x</c>).</summary>
internal sealed class _NegateNode: _Node
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="token">Token.</param>
	/// <param name="operand">Operand.</param>
	public _NegateNode(_Token token, _Node operand): base(token)
	{
		Operand = operand;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the operand.</summary>
	public _Node Operand
	{
		get;
	}
}



/// <summary>Statement kinds.</summary>
internal enum _StatementKind: int
{
	/// <summary>Expression.</summary>
	EXPRESSION = 0,

	/// <summary><c>use</c> command.</summary>
	USE = 1,

	/// <summary><c>show</c> command.</summary>
	SHOW = 2
}



/// <summary>This class represents a statement.</summary>
internal sealed class _Statement
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="kind">Kind.</param>
	/// <param name="token">First token.</param>
	public _Statement(_StatementKind kind, _Token token)
	{
		Kind = kind;
		Line = token.Line;
		Column = token.Column;
		Offset = token.Offset;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the kind.</summary>
	public _StatementKind Kind
	{
		get;
	}


	/// <summary>Gets or sets the expression of expression statements.</summary>
	public _Node? Expression
	{
		get; set;
	}


	/// <summary>Gets or sets the argument words of <c>use</c> and <c>show</c>.</summary>
	public List<string> Words
	{
		get; set;
	} = new();


	/// <summary>Gets the line (1-based).</summary>
	public int Line
	{
		get;
	}


	/// <summary>Gets the column (1-based).</summary>
	public int Column
	{
		get;
	}


	/// <summary>Gets the offset in the source.</summary>
	public int Offset
	{
		get;
	}


	/// <summary>Gets or sets the length in the source.</summary>
	public int Length
	{
		get; set;
	}


	/// <summary>Gets or sets the statement text.</summary>
	public string Text
	{
		get; set;
	} = "";
}
