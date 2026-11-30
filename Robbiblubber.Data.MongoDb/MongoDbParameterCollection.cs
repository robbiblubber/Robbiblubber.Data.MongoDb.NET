namespace Robbiblubber.Data.MongoDb;

using System.Collections;
using System.Data.Common;



/// <summary>This class implements the parameter collection of a MongoDB command.</summary>
public sealed class MongoDbParameterCollection: DbParameterCollection, IList<MongoDbParameter>
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parameters.</summary>
	private readonly List<MongoDbParameter> _Items = new();

	/// <summary>Lock object.</summary>
	private readonly object _Lock = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	internal MongoDbParameterCollection()
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Casts a value to a parameter.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the parameter.</returns>
	/// <exception cref="InvalidCastException">The value is not a <see cref="MongoDbParameter"/>.</exception>
	private static MongoDbParameter _Cast(object? value)
	{
		return ((value as MongoDbParameter) ?? throw new InvalidCastException("Value is not a MongoDbParameter."));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets a parameter by index.</summary>
	/// <param name="index">Index.</param>
	/// <returns>Returns the parameter.</returns>
	public new MongoDbParameter this[int index]
	{
		get { return _Items[index]; }
		set { _Items[index] = value; }
	}


	/// <summary>Gets or sets a parameter by name.</summary>
	/// <param name="parameterName">Parameter name with or without prefix.</param>
	/// <returns>Returns the parameter.</returns>
	/// <exception cref="IndexOutOfRangeException">There is no parameter with this name.</exception>
	public new MongoDbParameter this[string parameterName]
	{
		get { return (MongoDbParameter) GetParameter(parameterName); }
		set { SetParameter(parameterName, value); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Adds a parameter.</summary>
	/// <param name="parameter">Parameter.</param>
	/// <returns>Returns the parameter.</returns>
	public MongoDbParameter Add(MongoDbParameter parameter)
	{
		_Items.Add(parameter);
		return parameter;
	}


	/// <summary>Adds a parameter.</summary>
	/// <param name="parameterName">Parameter name.</param>
	/// <param name="value">Value.</param>
	/// <returns>Returns the parameter.</returns>
	public MongoDbParameter AddWithValue(string parameterName, object? value)
	{
		return Add(new MongoDbParameter(parameterName, value));
	}


	/// <summary>Returns if the collection contains a parameter.</summary>
	/// <param name="item">Parameter.</param>
	/// <returns>Returns TRUE if the collection contains the parameter, otherwise returns FALSE.</returns>
	public bool Contains(MongoDbParameter item)
	{
		return _Items.Contains(item);
	}


	/// <summary>Copies the parameters to an array.</summary>
	/// <param name="array">Array.</param>
	/// <param name="arrayIndex">Start index.</param>
	public void CopyTo(MongoDbParameter[] array, int arrayIndex)
	{
		_Items.CopyTo(array, arrayIndex);
	}


	/// <summary>Returns the index of a parameter.</summary>
	/// <param name="item">Parameter.</param>
	/// <returns>Returns the index, or -1 if the parameter is not in the collection.</returns>
	public int IndexOf(MongoDbParameter item)
	{
		return _Items.IndexOf(item);
	}


	/// <summary>Inserts a parameter.</summary>
	/// <param name="index">Index.</param>
	/// <param name="item">Parameter.</param>
	public void Insert(int index, MongoDbParameter item)
	{
		_Items.Insert(index, item);
	}


	/// <summary>Removes a parameter.</summary>
	/// <param name="item">Parameter.</param>
	/// <returns>Returns TRUE if the parameter has been removed, otherwise returns FALSE.</returns>
	public bool Remove(MongoDbParameter item)
	{
		return _Items.Remove(item);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbParameterCollection                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override int Count
	{
		get { return _Items.Count; }
	}


	/// <inheritdoc/>
	public override object SyncRoot
	{
		get { return _Lock; }
	}


	/// <inheritdoc/>
	public override int Add(object value)
	{
		_Items.Add(_Cast(value));
		return (_Items.Count - 1);
	}


	/// <inheritdoc/>
	public override void AddRange(Array values)
	{
		foreach(object? i in values) { _Items.Add(_Cast(i)); }
	}


	/// <inheritdoc/>
	public override void Clear()
	{
		_Items.Clear();
	}


	/// <inheritdoc/>
	public override bool Contains(object value)
	{
		return ((value is MongoDbParameter p) && _Items.Contains(p));
	}


	/// <inheritdoc/>
	public override bool Contains(string value)
	{
		return (IndexOf(value) >= 0);
	}


	/// <inheritdoc/>
	public override void CopyTo(Array array, int index)
	{
		((ICollection) _Items).CopyTo(array, index);
	}


	/// <inheritdoc/>
	public override IEnumerator GetEnumerator()
	{
		return _Items.GetEnumerator();
	}


	/// <inheritdoc/>
	public override int IndexOf(object value)
	{
		return ((value is MongoDbParameter p) ? _Items.IndexOf(p) : -1);
	}


	/// <inheritdoc/>
	public override int IndexOf(string parameterName)
	{
		string key = MongoDbParameter._Normalize(parameterName);
		for(int i = 0; i < _Items.Count; i++)
		{
			if(_Items[i]._Key == key) { return i; }
		}
		for(int i = 0; i < _Items.Count; i++)
		{
			if(string.Equals(_Items[i]._Key, key, StringComparison.OrdinalIgnoreCase)) { return i; }
		}
		return -1;
	}


	/// <inheritdoc/>
	public override void Insert(int index, object value)
	{
		_Items.Insert(index, _Cast(value));
	}


	/// <inheritdoc/>
	public override void Remove(object value)
	{
		_Items.Remove(_Cast(value));
	}


	/// <inheritdoc/>
	public override void RemoveAt(int index)
	{
		_Items.RemoveAt(index);
	}


	/// <inheritdoc/>
	public override void RemoveAt(string parameterName)
	{
		int i = IndexOf(parameterName);
		if(i < 0) { throw new IndexOutOfRangeException("No parameter named '" + parameterName + "'."); }
		_Items.RemoveAt(i);
	}


	/// <inheritdoc/>
	protected override DbParameter GetParameter(int index)
	{
		return _Items[index];
	}


	/// <inheritdoc/>
	protected override DbParameter GetParameter(string parameterName)
	{
		int i = IndexOf(parameterName);
		if(i < 0) { throw new IndexOutOfRangeException("No parameter named '" + parameterName + "'."); }
		return _Items[i];
	}


	/// <inheritdoc/>
	protected override void SetParameter(int index, DbParameter value)
	{
		_Items[index] = _Cast(value);
	}


	/// <inheritdoc/>
	protected override void SetParameter(string parameterName, DbParameter value)
	{
		int i = IndexOf(parameterName);
		if(i < 0) { _Items.Add(_Cast(value)); } else { _Items[i] = _Cast(value); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IList<MongoDbParameter>                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	void ICollection<MongoDbParameter>.Add(MongoDbParameter item)
	{
		_Items.Add(item);
	}


	/// <inheritdoc/>
	IEnumerator<MongoDbParameter> IEnumerable<MongoDbParameter>.GetEnumerator()
	{
		return _Items.GetEnumerator();
	}
}
