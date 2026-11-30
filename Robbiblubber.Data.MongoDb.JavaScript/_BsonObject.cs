namespace Robbiblubber.Data.MongoDb.JavaScript;

using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

using MongoDB.Bson;
using MongoDB.Bson.IO;



/// <summary>This class wraps a BSON value that has no JavaScript equivalent (Int64, Decimal128, ObjectId, binary data,
/// timestamps, …), so that it keeps its type when it is written back. All wrappers have <c>toString()</c>,
/// <c>valueOf()</c>, <c>toJSON()</c> (relaxed Extended JSON; canonical for Int64 values that a number cannot represent exactly) and <c>equals(other)</c>.</summary>
internal sealed class _BsonObject: ObjectInstance
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Largest integer that JavaScript numbers represent exactly.</summary>
	private const long _MAX_SAFE_INTEGER = 9007199254740991;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Relaxed Extended JSON settings.</summary>
	private static readonly JsonWriterSettings _RELAXED = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

	/// <summary>Canonical Extended JSON settings.</summary>
	private static readonly JsonWriterSettings _CANONICAL = new() { OutputMode = JsonOutputMode.CanonicalExtendedJson };

	/// <summary>Shell JSON settings.</summary>
	private static readonly JsonWriterSettings _SHELL = new() { OutputMode = JsonOutputMode.Shell };



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runtime.</summary>
	private readonly _Runtime _Runtime;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="runtime">Runtime.</param>
	/// <param name="value">Value.</param>
	public _BsonObject(_Runtime runtime, BsonValue value): base(runtime._Engine)
	{
		_Runtime = runtime;
		_Value = value;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a function.</summary>
	/// <param name="name">Name.</param>
	/// <param name="f">Implementation.</param>
	/// <returns>Returns the function.</returns>
	private JsValue _Function(string name, Func<JsValue> f)
	{
		return new ClrFunction(_Runtime._Engine, name, (t, a) => f());
	}


	/// <summary>Gets the text of the value.</summary>
	/// <returns>Returns the text.</returns>
	private string _Text()
	{
		switch(_Value.BsonType)
		{
			case BsonType.ObjectId: return _Value.AsObjectId.ToString();
			case BsonType.Int32:
			case BsonType.Int64:
			case BsonType.Double:
			case BsonType.Decimal128:
			case BsonType.String:
			case BsonType.Symbol:
				return (_Value.ToString() ?? "");
			case BsonType.JavaScript: return _Value.AsBsonJavaScript.Code;
			case BsonType.Binary:
				BsonBinaryData b = _Value.AsBsonBinaryData;
				if((b.SubType == BsonBinarySubType.UuidStandard) && (b.Bytes.Length == 16)) { return b.ToGuid(GuidRepresentation.Standard).ToString(); }
				return Convert.ToBase64String(b.Bytes);
		}
		return _Value.ToJson(_SHELL);
	}


	/// <summary>Gets the primitive value.</summary>
	/// <returns>Returns the value.</returns>
	private JsValue _Primitive()
	{
		switch(_Value.BsonType)
		{
			case BsonType.Int32:
			case BsonType.Int64:
			case BsonType.Double:
				return _Value.ToDouble();
			case BsonType.Decimal128: return (double) _Value.AsDecimal128;
		}
		return _Text();
	}


	/// <summary>Gets a property of a specific type.</summary>
	/// <param name="name">Name.</param>
	/// <returns>Returns the property, or NULL if there is none.</returns>
	private JsValue? _TypeProperty(string name)
	{
		switch(_Value.BsonType)
		{
			case BsonType.ObjectId:
				switch(name)
				{
					case "str": return _Text();
					case "toHexString": return _Function(name, () => _Text());
					case "getTimestamp": return _Function(name, () => new JsDate(_Runtime._Engine, new DateTimeOffset(_Value.AsObjectId.CreationTime).ToUnixTimeMilliseconds()));
				}
				break;
			case BsonType.Int64:
			case BsonType.Decimal128:
			case BsonType.Int32:
			case BsonType.Double:
				if(name == "toNumber") { return _Function(name, _Primitive); }
				break;
			case BsonType.Binary:
				BsonBinaryData b = _Value.AsBsonBinaryData;
				switch(name)
				{
					case "base64": return _Function(name, () => Convert.ToBase64String(b.Bytes));
					case "hex": return _Function(name, () => Convert.ToHexString(b.Bytes).ToLowerInvariant());
					case "subtype": return _Function(name, () => (int) b.SubType);
					case "length": return b.Bytes.Length;
				}
				break;
			case BsonType.Timestamp:
				BsonTimestamp ts = _Value.AsBsonTimestamp;
				switch(name)
				{
					case "t": return ts.Timestamp;
					case "i": return ts.Increment;
					case "getTime": return _Function(name, () => ts.Timestamp);
					case "getInc": return _Function(name, () => ts.Increment);
				}
				break;
			case BsonType.JavaScript:
			case BsonType.JavaScriptWithScope:
				if(name == "code") { return _Value.AsBsonJavaScript.Code; }
				if((name == "scope") && (_Value is BsonJavaScriptWithScope ws)) { return _Runtime._ToJs(ws.Scope); }
				break;
			case BsonType.RegularExpression:
				if(name == "pattern") { return _Value.AsBsonRegularExpression.Pattern; }
				if(name == "options") { return _Value.AsBsonRegularExpression.Options; }
				break;
		}
		return null;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the BSON value.</summary>
	internal BsonValue _Value
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] ObjectInstance                                                                                        //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override JsValue Get(JsValue property, JsValue receiver)
	{
		if(property.IsSymbol() || (GetOwnProperty(property) != PropertyDescriptor.Undefined)) { return base.Get(property, receiver); }

		string name = property.ToString();
		JsValue? t = _TypeProperty(name);
		if(t != null) { return t; }

		switch(name)
		{
			case "toString": return _Function(name, () => _Text());
			case "valueOf": return _Function(name, _Primitive);
			case "toJSON":
				return _Function(name, () =>
				{
					bool exact = ((_Value.BsonType != BsonType.Int64) || (Math.Abs(_Value.AsInt64) <= _MAX_SAFE_INTEGER));
					string json = _Value.ToJson(exact ? _RELAXED : _CANONICAL);
					JsValue j = _Runtime._Engine.Global.Get("JSON");
					return _Runtime._Engine.Call(j.Get("parse"), j, [json]);
				});
			case "equals":
				return new ClrFunction(_Runtime._Engine, name, (t, a) => _Value.Equals(_Runtime._ToBson(_Runtime._Arg(a, 0))));
			case "_bsontype":
				return _Value.BsonType.ToString();
		}
		return base.Get(property, receiver);
	}
}
