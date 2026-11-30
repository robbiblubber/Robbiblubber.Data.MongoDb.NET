namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;



/// <summary>This class implements user management on the database (<c>db.createUser(…)</c> and so on). The commands run
/// without the session of the connection.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "createUser", "updateUser", "dropUser", "dropAllUsers", "getUser", "getUsers", "grantRolesToUser",
			   "revokeRolesFromUser", "changeUserPassword")]
internal sealed class _UserMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Appends an optional write concern argument to a command.</summary>
	/// <param name="call">Call.</param>
	/// <param name="command">Command.</param>
	/// <param name="index">Argument index.</param>
	/// <returns>Returns the command.</returns>
	internal static BsonDocument _WithWriteConcern(MongoDbMethodCall call, BsonDocument command, int index)
	{
		BsonValue? v = call.GetValue(index);
		if((v == null) || v.IsBsonNull) { return command; }

		_Options._WriteConcern(call, v);
		command["writeConcern"] = v;
		return command;
	}


	/// <summary>Gets a role array argument. Roles are names (of the current database) or <c>{ role, db }</c> documents.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Argument index.</param>
	/// <param name="name">Argument name.</param>
	/// <returns>Returns the roles.</returns>
	internal static BsonArray _Roles(MongoDbMethodCall call, int index, string name = "roles")
	{
		BsonArray rval = (call.GetArray(index, name) ?? throw call.Error(name + " must be an array."));
		foreach(BsonValue i in rval)
		{
			if(!(i.IsString || i.IsBsonDocument)) { throw call.Error(name + " must contain role names or { role, db } documents."); }
		}
		return rval;
	}


	/// <summary>Adds an option document to a command, accepting only the given options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="command">Command.</param>
	/// <param name="index">Argument index.</param>
	/// <param name="allowed">Allowed option names.</param>
	/// <returns>Returns the command.</returns>
	internal static BsonDocument _AddOptions(MongoDbMethodCall call, BsonDocument command, int index, params string[] allowed)
	{
		BsonDocument? o = call.GetDocument(index, "options");
		if(o == null) { return command; }
		foreach(BsonElement i in o)
		{
			if(!allowed.Contains(i.Name)) { throw _Options._Unknown(call, i.Name); }
			command[i.Name] = i.Value;
		}
		return command;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		BsonDocument cmd;
		int wc = 1;
		switch(call.Name.ToLowerInvariant())
		{
			case "createuser":
			{
				call.CheckArguments(1, 2);
				BsonDocument u = call.GetRequiredDocument(0, "user");
				if((!u.TryGetValue("user", out BsonValue name)) || (!name.IsString)) { throw call.Error("The user document needs a 'user' name."); }
				cmd = new BsonDocument("createUser", name);
				foreach(BsonElement i in u)
				{
					if(i.Name == "user") { continue; }
					if(i.Name is not ("pwd" or "customData" or "roles" or "authenticationRestrictions" or "mechanisms" or "digestPassword"))
					{
						throw call.Error("Unknown user field '" + i.Name + "'.");
					}
					cmd[i.Name] = i.Value;
				}
				if(!cmd.Contains("roles")) { cmd["roles"] = new BsonArray(); }
				break;
			}

			case "updateuser":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument("updateUser", call.GetRequiredString(0, "user name"));
				foreach(BsonElement i in call.GetRequiredDocument(1, "update"))
				{
					if(i.Name is not ("pwd" or "customData" or "roles" or "authenticationRestrictions" or "mechanisms" or "digestPassword"))
					{
						throw call.Error("Unknown user field '" + i.Name + "'.");
					}
					cmd[i.Name] = i.Value;
				}
				wc = 2;
				break;

			case "dropuser":
				call.CheckArguments(1, 2);
				cmd = new BsonDocument("dropUser", call.GetRequiredString(0, "user name"));
				break;

			case "dropallusers":
				call.CheckArguments(0, 1);
				cmd = new BsonDocument("dropAllUsersFromDatabase", 1);
				wc = 0;
				break;

			case "getuser":
			{
				call.CheckArguments(1, 2);
				cmd = new BsonDocument("usersInfo", new BsonDocument { { "user", call.GetRequiredString(0, "user name") }, { "db", db.Name } });
				_AddOptions(call, cmd, 1, "showCredentials", "showCustomData", "showPrivileges", "showAuthenticationRestrictions");
				BsonArray users = (await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false))["users"].AsBsonArray;
				return ((users.Count == 0) ? BsonNull.Value : users[0]);
			}

			case "getusers":
				call.CheckArguments(0, 1);
				cmd = _AddOptions(call, new BsonDocument("usersInfo", 1), 0, "showCredentials", "showCustomData", "showPrivileges",
								  "showAuthenticationRestrictions", "filter");
				return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);

			case "grantrolestouser":
			case "revokerolesfromuser":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument { { ((call.Name.ToLowerInvariant() == "grantrolestouser") ? "grantRolesToUser" : "revokeRolesFromUser"),
										   call.GetRequiredString(0, "user name") }, { "roles", _Roles(call, 1) } };
				wc = 2;
				break;

			case "changeuserpassword":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument { { "updateUser", call.GetRequiredString(0, "user name") }, { "pwd", call.GetRequiredString(1, "password") } };
				wc = 2;
				break;

			default:
				throw call.Error("Unknown method.");
		}

		cmd = _WithWriteConcern(call, cmd, wc);
		return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);
	}
}



/// <summary>This class implements role management on the database (<c>db.createRole(…)</c> and so on). The commands run
/// without the session of the connection.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "createRole", "updateRole", "dropRole", "dropAllRoles", "getRole", "getRoles", "grantRolesToRole",
			   "revokeRolesFromRole", "grantPrivilegesToRole", "revokePrivilegesFromRole")]
internal sealed class _RoleMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a privilege array argument.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Argument index.</param>
	/// <returns>Returns the privileges.</returns>
	private static BsonArray _Privileges(MongoDbMethodCall call, int index)
	{
		BsonArray rval = (call.GetArray(index, "privileges") ?? throw call.Error("privileges must be an array."));
		foreach(BsonValue i in rval)
		{
			if(!i.IsBsonDocument) { throw call.Error("privileges must contain { resource, actions } documents."); }
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		BsonDocument cmd;
		int wc = 1;
		switch(call.Name.ToLowerInvariant())
		{
			case "createrole":
			{
				call.CheckArguments(1, 2);
				BsonDocument r = call.GetRequiredDocument(0, "role");
				if((!r.TryGetValue("role", out BsonValue name)) || (!name.IsString)) { throw call.Error("The role document needs a 'role' name."); }
				cmd = new BsonDocument("createRole", name);
				foreach(BsonElement i in r)
				{
					if(i.Name == "role") { continue; }
					if(i.Name is not ("privileges" or "roles" or "authenticationRestrictions")) { throw call.Error("Unknown role field '" + i.Name + "'."); }
					cmd[i.Name] = i.Value;
				}
				if(!cmd.Contains("privileges")) { cmd["privileges"] = new BsonArray(); }
				if(!cmd.Contains("roles")) { cmd["roles"] = new BsonArray(); }
				break;
			}

			case "updaterole":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument("updateRole", call.GetRequiredString(0, "role name"));
				foreach(BsonElement i in call.GetRequiredDocument(1, "update"))
				{
					if(i.Name is not ("privileges" or "roles" or "authenticationRestrictions")) { throw call.Error("Unknown role field '" + i.Name + "'."); }
					cmd[i.Name] = i.Value;
				}
				wc = 2;
				break;

			case "droprole":
				call.CheckArguments(1, 2);
				cmd = new BsonDocument("dropRole", call.GetRequiredString(0, "role name"));
				break;

			case "dropallroles":
				call.CheckArguments(0, 1);
				cmd = new BsonDocument("dropAllRolesFromDatabase", 1);
				wc = 0;
				break;

			case "getrole":
			{
				call.CheckArguments(1, 2);
				cmd = new BsonDocument("rolesInfo", new BsonDocument { { "role", call.GetRequiredString(0, "role name") }, { "db", db.Name } });
				_UserMethods._AddOptions(call, cmd, 1, "showPrivileges", "showBuiltinRoles", "showAuthenticationRestrictions");
				BsonArray roles = (await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false))["roles"].AsBsonArray;
				return ((roles.Count == 0) ? BsonNull.Value : roles[0]);
			}

			case "getroles":
				call.CheckArguments(0, 1);
				cmd = _UserMethods._AddOptions(call, new BsonDocument("rolesInfo", 1), 0, "showPrivileges", "showBuiltinRoles", "showAuthenticationRestrictions");
				return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);

			case "grantrolestorole":
			case "revokerolesfromrole":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument { { ((call.Name.ToLowerInvariant() == "grantrolestorole") ? "grantRolesToRole" : "revokeRolesFromRole"),
										   call.GetRequiredString(0, "role name") }, { "roles", _UserMethods._Roles(call, 1) } };
				wc = 2;
				break;

			case "grantprivilegestorole":
			case "revokeprivilegesfromrole":
				call.CheckArguments(2, 3);
				cmd = new BsonDocument { { ((call.Name.ToLowerInvariant() == "grantprivilegestorole") ? "grantPrivilegesToRole" : "revokePrivilegesFromRole"),
										   call.GetRequiredString(0, "role name") }, { "privileges", _Privileges(call, 1) } };
				wc = 2;
				break;

			default:
				throw call.Error("Unknown method.");
		}

		cmd = _UserMethods._WithWriteConcern(call, cmd, wc);
		return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);
	}
}
