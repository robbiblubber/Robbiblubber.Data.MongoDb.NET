namespace Robbiblubber.Data.MongoDb;

using System.Collections;
using System.Globalization;

using MongoDB.Bson;



/// <summary>This class converts values between .NET and BSON.</summary>
internal static class _Values
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts a .NET value into a BSON value.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the BSON value.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted.</exception>
	internal static BsonValue _ToBson(object? value)
	{
		switch(value)
		{
			case null:
			case DBNull:
				return BsonNull.Value;
			case BsonValue v: return v;
			case string s: return new BsonString(s);
			case char c: return new BsonString(c.ToString());
			case bool b: return (b ? BsonBoolean.True : BsonBoolean.False);
			case int i: return new BsonInt32(i);
			case short i: return new BsonInt32(i);
			case byte i: return new BsonInt32(i);
			case sbyte i: return new BsonInt32(i);
			case ushort i: return new BsonInt32(i);
			case long i: return new BsonInt64(i);
			case uint i: return new BsonInt64(i);
			case ulong i: return ((i <= long.MaxValue) ? new BsonInt64((long) i) : new BsonDecimal128(new Decimal128((decimal) i)));
			case double d: return new BsonDouble(d);
			case float d: return new BsonDouble(d);
			case decimal d: return new BsonDecimal128(new Decimal128(d));
			case DateTime d: return new BsonDateTime(((d.Kind == DateTimeKind.Local) ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc)));
			case DateTimeOffset d: return new BsonDateTime(d.UtcDateTime);
			case DateOnly d: return new BsonDateTime(d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
			case TimeSpan t: return new BsonInt64((long) t.TotalMilliseconds);
			case Guid g: return new BsonBinaryData(g, GuidRepresentation.Standard);
			case byte[] a: return new BsonBinaryData(a);
			case ObjectId o: return new BsonObjectId(o);
			case Decimal128 d: return new BsonDecimal128(d);
			case Enum e: return new BsonInt64(Convert.ToInt64(e, CultureInfo.InvariantCulture));
			case IDictionary d:
				BsonDocument doc = new();
				foreach(DictionaryEntry i in d) { doc[Convert.ToString(i.Key, CultureInfo.InvariantCulture) ?? ""] = _ToBson(i.Value); }
				return doc;
			case IEnumerable l:
				BsonArray arr = new();
				foreach(object? i in l) { arr.Add(_ToBson(i)); }
				return arr;
		}

		try
		{
			return value.ToBsonDocument(value.GetType());
		}
		catch(Exception ex) { throw new InvalidCastException("Cannot convert a value of type " + value.GetType().Name + " to BSON.", ex); }
	}


	/// <summary>Converts a BSON value into the .NET value returned by data readers.</summary>
	/// <param name="value">BSON value.</param>
	/// <returns>Returns the .NET value; DBNull for null and missing values.</returns>
	internal static object _FromBson(BsonValue? value)
	{
		if(value == null) { return DBNull.Value; }

		switch(value.BsonType)
		{
			case BsonType.Null:
			case BsonType.Undefined:
				return DBNull.Value;
			case BsonType.Int32: return value.AsInt32;
			case BsonType.Int64: return value.AsInt64;
			case BsonType.Double: return value.AsDouble;
			case BsonType.String: return value.AsString;
			case BsonType.Boolean: return value.AsBoolean;
			case BsonType.ObjectId: return value.AsObjectId;
			case BsonType.Symbol: return value.AsBsonSymbol.Name;
			case BsonType.Decimal128:
				Decimal128 d = value.AsDecimal128;
				try
				{
					if(!(Decimal128.IsNaN(d) || Decimal128.IsInfinity(d))) { return Decimal128.ToDecimal(d); }
				}
				catch(OverflowException) {}
				return d;
			case BsonType.DateTime:
				BsonDateTime dt = value.AsBsonDateTime;
				if((dt.MillisecondsSinceEpoch >= BsonConstants.DateTimeMinValueMillisecondsSinceEpoch) &&
				   (dt.MillisecondsSinceEpoch <= BsonConstants.DateTimeMaxValueMillisecondsSinceEpoch))
				{
					return dt.ToUniversalTime();
				}
				return dt;
			case BsonType.Binary:
				BsonBinaryData b = value.AsBsonBinaryData;
				if((b.SubType == BsonBinarySubType.UuidStandard) && (b.Bytes.Length == 16)) { return b.ToGuid(GuidRepresentation.Standard); }
				return b.Bytes;
		}
		return value;
	}


	/// <summary>Returns the type name of a BSON type as used by mongosh (<c>$type</c> aliases).</summary>
	/// <param name="type">BSON type.</param>
	/// <returns>Returns the type name.</returns>
	internal static string _GetTypeName(BsonType type)
	{
		return type switch
		{
			BsonType.Double => "double",
			BsonType.String => "string",
			BsonType.Document => "object",
			BsonType.Array => "array",
			BsonType.Binary => "binData",
			BsonType.Undefined => "undefined",
			BsonType.ObjectId => "objectId",
			BsonType.Boolean => "bool",
			BsonType.DateTime => "date",
			BsonType.Null => "null",
			BsonType.RegularExpression => "regex",
			BsonType.JavaScript => "javascript",
			BsonType.Symbol => "symbol",
			BsonType.JavaScriptWithScope => "javascriptWithScope",
			BsonType.Int32 => "int",
			BsonType.Timestamp => "timestamp",
			BsonType.Int64 => "long",
			BsonType.Decimal128 => "decimal",
			BsonType.MinKey => "minKey",
			BsonType.MaxKey => "maxKey",
			_ => type.ToString()
		};
	}
}
