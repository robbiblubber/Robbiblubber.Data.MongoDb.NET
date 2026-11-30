namespace Robbiblubber.Data.MongoDb;



/// <summary>Defines how documents are returned by a data reader.</summary>
public enum MongoDbResultShape: int
{
	/// <summary>One column per top-level field. The columns are taken from the first documents of a result; fields that appear
	/// later are returned in an additional column <c>$more</c>.</summary>
	COLUMNS = 0,

	/// <summary>One column <c>document</c> with the whole document.</summary>
	DOCUMENT = 1
}
