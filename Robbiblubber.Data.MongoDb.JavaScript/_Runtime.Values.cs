namespace Robbiblubber.Data.MongoDb.JavaScript;

using System.Numerics;
using System.Runtime.CompilerServices;

using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;

using MongoDB.Bson;



/// <summary>This part converts values between JavaScript and BSON.</summary>
internal sealed partial class _Runtime
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Maximum nesting depth of converted values.</summary>
	private const int _MAX_DEPTH = 100;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>BSON values that JavaScript objects and arrays were converted from.</summary>
	private readonly ConditionalWeakTable<ObjectInstance, BsonValue> _Origins = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns the original value if a converted number equals it, so that numbers keep their BSON type (a Double
	/// <c>1.0</c> read from the server stays a Double when it is written back).</summary>
	/// <param name="value">Converted value.</param>
	/// <param name="origin">Original value.</param>
	/// <returns>Returns the value to use.</returns>
	private static BsonValue _Keep(BsonValue value, BsonValue? origin)
	{
		if((origin != null) && value.IsNumeric && origin.IsNumeric && (value.BsonType != origin.BsonType) &&
		   (origin.BsonType != BsonType.Decimal128) && (value.ToDouble() == origin.ToDouble())) { return origin; }
		return value;
	}


	/// <summary>Converts a JavaScript value to BSON.</summary>
	/// <param name="value">Value.</param>
	/// <param name="depth">Depth.</param>
	/// <returns>Returns the BSON value.</returns>
	private BsonValue _ToBson(JsValue value, int depth)
	{
		if(depth > _MAX_DEPTH) { throw _JsError("The value is nested too deeply or contains itself."); }

		switch(value.Type)
		{
			case Types.Undefined: return BsonUndefined.Value;
			case Types.Null: return BsonNull.Value;
			case Types.Boolean: return (BsonBoolean) value.AsBoolean();
			case Types.String: return new BsonString(value.AsString());
			case Types.Number: return _Number(value.AsNumber());
			case Types.BigInt: return _BigInt(TypeConverter.ToBigInt(value));
			case Types.Symbol: throw _JsError("A symbol cannot be converted to BSON.");
		}

		switch(value)
		{
			case _BsonObject b: return b._Value;
			case _ShellObject s: throw _JsError("Cannot use " + _Describe(s._Target) + " as a value.");
		}

		if(value.IsDate())
		{
			double ms = value.AsDate().DateValue;
			if(double.IsNaN(ms)) { throw _JsError("Invalid date."); }
			return new BsonDateTime((long) ms);
		}
		if(value.IsRegExp())
		{
			ObjectInstance r = value.AsObject();
			string flags = new(TypeConverter.ToString(r.Get("flags")).Where(m => "imsux".Contains(m)).OrderBy(m => m).ToArray());
			return new BsonRegularExpression(TypeConverter.ToString(r.Get("source")), flags);
		}
		if(value.IsCallable())
		{
			if(ReferenceEquals(value, _MinKey)) { return BsonMinKey.Value; }
			if(ReferenceEquals(value, _MaxKey)) { return BsonMaxKey.Value; }
			return new BsonJavaScript(TypeConverter.ToString(value));
		}
		if(value.IsArray())
		{
			ObjectInstance a = value.AsObject();
			BsonArray? origin = (_Origins.TryGetValue(a, out BsonValue? oa) ? (oa as BsonArray) : null);
			uint n = (uint) TypeConverter.ToLength(a.Get("length"));
			BsonArray rval = new((int) n);
			for(uint i = 0; i < n; i++)
			{
				BsonValue v = _ToBson(a.Get(i), (depth + 1));
				rval.Add(v.IsBsonUndefined ? BsonNull.Value : _Keep(v, (((origin != null) && (i < origin.Count)) ? origin[(int) i] : null)));
			}
			return rval;
		}

		ObjectInstance o = value.AsObject();
		BsonDocument? od = (_Origins.TryGetValue(o, out BsonValue? ov) ? (ov as BsonDocument) : null);
		BsonDocument doc = new();
		foreach(JsValue i in o.GetOwnPropertyKeys(Types.String))
		{
			PropertyDescriptor? p = o.GetOwnProperty(i);
			if((p == PropertyDescriptor.Undefined) || (!p.Enumerable)) { continue; }

			BsonValue v = _ToBson(o.Get(i), (depth + 1));
			if(v.IsBsonUndefined) { continue; }
			string key = i.ToString();
			doc[key] = _Keep(v, od?.GetValue(key, null));
		}
		return doc;
	}


	/// <summary>Converts a JavaScript number to BSON: integers that fit become Int32, all others Double.</summary>
	/// <param name="d">Number.</param>
	/// <returns>Returns the BSON value.</returns>
	private static BsonValue _Number(double d)
	{
		if((d >= int.MinValue) && (d <= int.MaxValue) && (Math.Floor(d) == d) && (!((d == 0) && double.IsNegative(d)))) { return new BsonInt32((int) d); }
		return new BsonDouble(d);
	}


	/// <summary>Converts a big integer to BSON (Int64 or Decimal128).</summary>
	/// <param name="n">Number.</param>
	/// <returns>Returns the BSON value.</returns>
	private BsonValue _BigInt(BigInteger n)
	{
		if((n >= long.MinValue) && (n <= long.MaxValue)) { return new BsonInt64((long) n); }
		if(Decimal128.TryParse(n.ToString(), out Decimal128 d)) { return new BsonDecimal128(d); }
		throw _JsError("The BigInt is too large for BSON.");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts a JavaScript value to BSON. Objects become documents (undefined properties are left out), arrays
	/// arrays, Date DateTime, RegExp regular expressions, functions code; integers that fit become Int32, other numbers Double.
	/// Numbers of objects and arrays that were read from BSON keep their type if their value has not changed.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the BSON value.</returns>
	internal BsonValue _ToBson(JsValue value)
	{
		return _ToBson(value, 0);
	}


	/// <summary>Converts a BSON value to JavaScript. Documents become plain objects, arrays arrays, Int32 and Double numbers,
	/// DateTime Date; Int64, Decimal128, ObjectId, binary data, timestamps and the other BSON types become wrapper objects
	/// that keep their type when they are written back.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the JavaScript value.</returns>
	internal JsValue _ToJs(BsonValue? value)
	{
		switch(value)
		{
			case null: return JsValue.Undefined;
			case BsonDocument d:
				JsObject o = new(_Engine);
				foreach(BsonElement i in d) { o.CreateDataProperty(i.Name, _ToJs(i.Value)); }
				_Origins.AddOrUpdate(o, d);
				return o;
			case BsonArray a:
				JsArray arr = new(_Engine, a.Select(_ToJs).ToArray());
				_Origins.AddOrUpdate(arr, a);
				return arr;
		}

		switch(value.BsonType)
		{
			case BsonType.Int32: return value.AsInt32;
			case BsonType.Double: return value.AsDouble;
			case BsonType.String: return value.AsString;
			case BsonType.Boolean: return value.AsBoolean;
			case BsonType.Null: return JsValue.Null;
			case BsonType.Undefined: return JsValue.Undefined;
			case BsonType.DateTime: return new JsDate(_Engine, value.AsBsonDateTime.MillisecondsSinceEpoch);
			case BsonType.RegularExpression:
				BsonRegularExpression r = value.AsBsonRegularExpression;
				if(r.Options.All(m => "imsu".Contains(m)))
				{
					try
					{
						return _Engine.Construct("RegExp", r.Pattern, r.Options);
					}
					catch(JavaScriptException) {}
				}
				break;
		}
		return new _BsonObject(this, value);
	}


	/// <summary>Converts a value from a BSON function (<c>NumberInt(…)</c>, <c>Double(…)</c>, …); numbers stay wrapper objects, so
	/// that they keep their BSON type.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the JavaScript value.</returns>
	internal JsValue _ToJsTyped(object? value)
	{
		if((value is BsonValue b) && ((b.BsonType == BsonType.Int32) || (b.BsonType == BsonType.Double))) { return new _BsonObject(this, b); }
		return _Wrap(value);
	}
}
