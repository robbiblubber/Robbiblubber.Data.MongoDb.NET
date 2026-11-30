namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using System.Globalization;

using MongoDB.Bson;



/// <summary>This class implements the global helper functions of the shell (<c>ObjectId()</c>, <c>ISODate()</c> …).</summary>
[MongoDbMethod(null, "ObjectId", "ISODate", "Date", "NumberInt", "Int32", "NumberLong", "Long", "NumberDecimal", "Decimal128",
			   "Double", "UUID", "BinData", "HexData", "Timestamp", "MinKey", "MaxKey", "DBRef", "RegExp", "Code")]
internal sealed class _GlobalFunctions: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses a date string.</summary>
	/// <param name="call">Call.</param>
	/// <param name="s">String.</param>
	/// <returns>Returns the date. Strings without time zone are UTC.</returns>
	private static BsonDateTime _ParseDate(MongoDbMethodCall call, string s)
	{
		if(DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset d))
		{
			return new BsonDateTime(d.UtcDateTime);
		}
		throw call.Error("Invalid date: '" + s + "'.");
	}


	/// <summary>Gets a number or numeric string argument as text.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the text.</returns>
	private static string _NumberText(MongoDbMethodCall call, BsonValue v)
	{
		if(v.IsString) { return v.AsString.Trim(); }
		if(v.IsNumeric) { return Convert.ToString(_Values._FromBson(v), CultureInfo.InvariantCulture)!; }
		throw call.Error("Number or numeric string expected.");
	}


	/// <summary>Converts a GUID string into BSON binary data.</summary>
	/// <param name="call">Call.</param>
	/// <param name="s">String.</param>
	/// <returns>Returns the binary data.</returns>
	private static BsonBinaryData _Uuid(MongoDbMethodCall call, string s)
	{
		if(!Guid.TryParse(s, out Guid g)) { throw call.Error("Invalid UUID: '" + s + "'."); }
		return new BsonBinaryData(g, GuidRepresentation.Standard);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		return ValueTask.FromResult<object?>(_Invoke(call));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Invokes a function.</summary>
	/// <param name="call">Call.</param>
	/// <returns>Returns the value.</returns>
	private static BsonValue _Invoke(MongoDbMethodCall call)
	{
		BsonValue? a0 = call.GetValue(0);
		switch(call.Name.ToLowerInvariant())
		{
			case "objectid":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonObjectId(ObjectId.GenerateNewId()); }
				if(a0.IsString && ObjectId.TryParse(a0.AsString, out ObjectId o)) { return new BsonObjectId(o); }
				if(a0.IsObjectId) { return a0; }
				throw call.Error("Invalid ObjectId: 24 hexadecimal characters expected.");

			case "isodate":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonDateTime(DateTime.UtcNow); }
				if(a0.IsString) { return _ParseDate(call, a0.AsString); }
				if(a0.IsNumeric) { return new BsonDateTime(call.ToInteger(a0)); }
				if(a0.IsBsonDateTime) { return a0; }
				throw call.Error("Invalid date.");

			case "date":
				if(!call.IsNew)
				{
					string ds = DateTimeOffset.Now.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT'zzz", CultureInfo.InvariantCulture);
					return new BsonString(ds.Remove(ds.Length - 3, 1));
				}
				call.CheckArguments(0, 7);
				if(a0 == null) { return new BsonDateTime(DateTime.UtcNow); }
				if(call.Arguments.Count == 1)
				{
					if(a0.IsString) { return _ParseDate(call, a0.AsString); }
					if(a0.IsNumeric) { return new BsonDateTime(call.ToInteger(a0)); }
					if(a0.IsBsonDateTime) { return a0; }
					throw call.Error("Invalid date.");
				}
				int[] p = [0, 0, 1, 0, 0, 0, 0];
				for(int i = 0; i < call.Arguments.Count; i++) { p[i] = (int) call.ToInteger(call.Arguments[i]); }
				DateTime local = new DateTime(p[0], 1, 1, 0, 0, 0, DateTimeKind.Local).AddMonths(p[1]).AddDays(p[2] - 1).AddHours(p[3]).AddMinutes(p[4])
																					   .AddSeconds(p[5]).AddMilliseconds(p[6]);
				return new BsonDateTime(local.ToUniversalTime());

			case "numberint":
			case "int32":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonInt32(0); }
				if(double.TryParse(_NumberText(call, a0), NumberStyles.Float, CultureInfo.InvariantCulture, out double di) &&
				   (di >= int.MinValue) && (di <= int.MaxValue))
				{
					return new BsonInt32((int) Math.Truncate(di));
				}
				throw call.Error("Invalid 32-bit integer.");

			case "numberlong":
			case "long":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonInt64(0); }
				string ls = _NumberText(call, a0);
				if(long.TryParse(ls, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) { return new BsonInt64(l); }
				if(decimal.TryParse(ls, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal dl) && (dl >= long.MinValue) && (dl <= long.MaxValue))
				{
					return new BsonInt64((long) Math.Truncate(dl));
				}
				throw call.Error("Invalid 64-bit integer.");

			case "numberdecimal":
			case "decimal128":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonDecimal128(Decimal128.Parse("0")); }
				try
				{
					return new BsonDecimal128(Decimal128.Parse(_NumberText(call, a0)));
				}
				catch(FormatException) { throw call.Error("Invalid decimal."); }

			case "double":
				call.CheckArguments(1, 1);
				if(double.TryParse(_NumberText(call, a0!), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) { return new BsonDouble(d); }
				throw call.Error("Invalid double.");

			case "uuid":
				call.CheckArguments(0, 1);
				if(a0 == null) { return new BsonBinaryData(Guid.NewGuid(), GuidRepresentation.Standard); }
				return _Uuid(call, call.GetRequiredString(0, "UUID"));

			case "bindata":
				call.CheckArguments(2, 2);
				int sub = (int) call.ToInteger(a0!, "subtype");
				if((sub < 0) || (sub > 255)) { throw call.Error("Invalid subtype."); }
				try
				{
					return new BsonBinaryData(Convert.FromBase64String(call.GetRequiredString(1, "data")), (BsonBinarySubType) sub);
				}
				catch(FormatException) { throw call.Error("Invalid base64 data."); }

			case "hexdata":
				call.CheckArguments(2, 2);
				int hsub = (int) call.ToInteger(a0!, "subtype");
				if((hsub < 0) || (hsub > 255)) { throw call.Error("Invalid subtype."); }
				try
				{
					return new BsonBinaryData(Convert.FromHexString(call.GetRequiredString(1, "data")), (BsonBinarySubType) hsub);
				}
				catch(FormatException) { throw call.Error("Invalid hexadecimal data."); }

			case "timestamp":
				call.CheckArguments(0, 2);
				if(a0 == null) { return new BsonTimestamp(0); }
				long t, inc;
				if(a0 is BsonDocument td)
				{
					t = call.ToInteger(td.GetValue("t", 0), "t");
					inc = call.ToInteger(td.GetValue("i", 0), "i");
				}
				else
				{
					t = call.ToInteger(a0, "t");
					inc = ((call.Arguments.Count > 1) ? call.ToInteger(call.Arguments[1], "i") : 0);
				}
				if((t < 0) || (t > uint.MaxValue) || (inc < 0) || (inc > uint.MaxValue)) { throw call.Error("Timestamp out of range."); }
				return new BsonTimestamp((int) (uint) t, (int) (uint) inc);

			case "minkey":
				call.CheckArguments(0, 0);
				return BsonMinKey.Value;

			case "maxkey":
				call.CheckArguments(0, 0);
				return BsonMaxKey.Value;

			case "dbref":
				call.CheckArguments(2, 3);
				BsonDocument rval = new() { { "$ref", call.GetRequiredString(0, "collection") }, { "$id", call.Arguments[1] } };
				if(call.GetValue(2) != null) { rval.Add("$db", call.GetRequiredString(2, "database")); }
				return rval;

			case "regexp":
				call.CheckArguments(1, 2);
				if(a0 is BsonRegularExpression re) { return re; }
				string flags = ((call.GetValue(1) == null) ? "" : call.GetRequiredString(1, "flags"));
				return new BsonRegularExpression(call.GetRequiredString(0, "pattern"), flags.Replace("g", ""));

			case "code":
				call.CheckArguments(1, 1);
				return new BsonJavaScript(call.GetRequiredString(0, "code"));
		}
		throw call.Error("Unknown function.");
	}
}
