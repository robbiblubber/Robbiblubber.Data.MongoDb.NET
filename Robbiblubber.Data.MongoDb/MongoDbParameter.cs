namespace Robbiblubber.Data.MongoDb;

using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;



/// <summary>This class implements a parameter of a MongoDB command. Parameters are referenced as <c>@name</c> in the command
/// text and inserted as BSON values, never as text.</summary>
public sealed class MongoDbParameter: DbParameter
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parameter name.</summary>
	private string _Name = "";

	/// <summary>Database type.</summary>
	private DbType _DbType = DbType.Object;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbParameter()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="parameterName">Parameter name with or without prefix.</param>
	/// <param name="value">Value.</param>
	public MongoDbParameter(string parameterName, object? value)
	{
		ParameterName = parameterName;
		Value = value;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns a parameter name without prefix.</summary>
	/// <param name="name">Parameter name.</param>
	/// <returns>Returns the name without prefix.</returns>
	internal static string _Normalize(string? name)
	{
		name = (name ?? "").Trim();
		return (((name.Length > 0) && ((name[0] == '@') || (name[0] == ':'))) ? name[1..] : name);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the parameter name without prefix.</summary>
	internal string _Key
	{
		get { return _Normalize(_Name); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbParameter                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	[DefaultValue(DbType.Object)]
	public override DbType DbType
	{
		get { return _DbType; }
		set { _DbType = value; }
	}


	/// <inheritdoc/>
	/// <remarks>Only <see cref="ParameterDirection.Input"/> is supported.</remarks>
	[DefaultValue(ParameterDirection.Input)]
	public override ParameterDirection Direction
	{
		get { return ParameterDirection.Input; }
		set { if(value != ParameterDirection.Input) { throw new NotSupportedException("Only input parameters are supported."); } }
	}


	/// <inheritdoc/>
	public override bool IsNullable
	{
		get; set;
	} = true;


	/// <inheritdoc/>
	[AllowNull, DefaultValue("")]
	public override string ParameterName
	{
		get { return _Name; }
		set { _Name = (value ?? ""); }
	}


	/// <inheritdoc/>
	public override int Size
	{
		get; set;
	}


	/// <inheritdoc/>
	[AllowNull, DefaultValue("")]
	public override string SourceColumn
	{
		get; set;
	} = "";


	/// <inheritdoc/>
	public override bool SourceColumnNullMapping
	{
		get; set;
	}


	/// <inheritdoc/>
	public override object? Value
	{
		get; set;
	}


	/// <inheritdoc/>
	public override void ResetDbType()
	{
		_DbType = DbType.Object;
	}
}
