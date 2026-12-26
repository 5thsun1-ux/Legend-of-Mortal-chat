using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class EnumSource
{
	private static readonly string[] Targets = new string[2] { "Mortal.Core.RelationshipStatType", "Mortal.Core.CharacterType" };

	internal readonly List<EnumRow> Rows = new List<EnumRow>();

	internal readonly List<string> Found = new List<string>();

	internal readonly List<string> Diag = new List<string>();

	internal void Read()
	{
		for (int i = 0; i < Targets.Length; i++)
		{
			ReadOne(Targets[i]);
		}
	}

	private void ReadOne(string fullName)
	{
		Type type = GameBridge.FindType(fullName);
		if (type == null)
		{
			type = GameBridge.FindTypeBySimpleName(Simple(fullName));
		}
		if (type == null || !type.IsEnum)
		{
			Diag.Add(fullName + " : 없음");
			return;
		}
		string name = type.Name;
		int num = 0;
		try
		{
			Array values = Enum.GetValues(type);
			for (int i = 0; i < values.Length; i++)
			{
				object value = values.GetValue(i);
				string text = value.ToString();
				FieldInfo field = type.GetField(text, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				string text2 = AttributeString(field);
				if (string.IsNullOrEmpty(text2))
				{
					text2 = text;
				}
				EnumRow enumRow = new EnumRow();
				enumRow.Enum = name;
				enumRow.Id = text2;
				enumRow.Member = text;
				Rows.Add(enumRow);
				num++;
			}
			Diag.Add(fullName + " : " + num + "건");
			Found.Add(name);
		}
		catch (Exception ex)
		{
			GameBridge.Fail("enum " + name, ex);
			Diag.Add(fullName + " : 실패 " + ex.GetType().Name);
		}
	}

	private static string AttributeString(FieldInfo f)
	{
		if (f == null)
		{
			return null;
		}
		try
		{
			object[] customAttributes = f.GetCustomAttributes(inherit: true);
			for (int i = 0; i < customAttributes.Length; i++)
			{
				if (customAttributes[i] == null)
				{
					continue;
				}
				string name = customAttributes[i].GetType().Name;
				if (name.IndexOf("String", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Value", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Label", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					string text = GameBridge.FirstString(customAttributes[i], "value");
					if (!string.IsNullOrEmpty(text))
					{
						return text;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("attribute " + f.Name, ex);
		}
		return null;
	}

	private static string Simple(string fullName)
	{
		int num = fullName.LastIndexOf('.');
		return (num >= 0) ? fullName.Substring(num + 1) : fullName;
	}

	internal List<string> Ids()
	{
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < Rows.Count; i++)
		{
			if (hashSet.Add(Rows[i].Id))
			{
				list.Add(Rows[i].Id);
			}
		}
		return list;
	}

	internal string EnumOf(string id)
	{
		for (int i = 0; i < Rows.Count; i++)
		{
			if (Rows[i].Id == id)
			{
				return Rows[i].Enum;
			}
		}
		return string.Empty;
	}

	internal string MemberOf(string id)
	{
		for (int i = 0; i < Rows.Count; i++)
		{
			if (Rows[i].Id == id)
			{
				return Rows[i].Member;
			}
		}
		return string.Empty;
	}

	internal string Report()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("발견한 enum: ").Append((Found.Count != 0) ? string.Join(", ", Found.ToArray()) : "없음").Append('\n');
		for (int i = 0; i < Diag.Count; i++)
		{
			stringBuilder.Append("  ").Append(Diag[i]).Append('\n');
		}
		return stringBuilder.ToString();
	}
}
