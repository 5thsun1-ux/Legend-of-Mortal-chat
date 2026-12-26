using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class LeanSource
{
	private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	internal readonly Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.Ordinal);

	internal readonly List<string> Languages = new List<string>();

	internal readonly List<string> Diag = new List<string>();

	internal Type LeanType;

	internal object Instance;

	internal string CurrentLanguage = string.Empty;

	internal string Method = string.Empty;

	internal bool Locate()
	{
		LeanType = GameBridge.FindType("Lean.Localization.LeanLocalization");
		if (LeanType == null)
		{
			LeanType = GameBridge.FindTypeBySimpleName("LeanLocalization");
		}
		if (LeanType == null)
		{
			Diag.Add("LeanLocalization 타입 없음");
			return false;
		}
		Instance = GameBridge.StaticMember(LeanType, "Instance");
		if (Instance == null)
		{
			Instance = FindObject(LeanType);
		}
		if (Instance == null)
		{
			Instance = GameBridge.StaticMember(LeanType, "instance");
		}
		object obj = GameBridge.StaticMember(LeanType, "CurrentLanguage");
		CurrentLanguage = obj as string;
		if (string.IsNullOrEmpty(CurrentLanguage) && Instance != null)
		{
			object obj2 = GameBridge.Invoke(Instance, "GetCurrentLanguage");
			CurrentLanguage = obj2 as string;
		}
		Describe();
		CollectLanguages();
		return Instance != null || LeanType != null;
	}

	private static object FindObject(Type t)
	{
		try
		{
			MethodInfo method = typeof(Object).GetMethod("FindObjectOfType", new Type[1] { typeof(Type) });
			if (method != null)
			{
				return method.Invoke(null, new object[1] { t });
			}
			method = typeof(Object).GetMethod("FindObjectOfType", Type.EmptyTypes);
		}
		catch (Exception ex)
		{
			GameBridge.Fail("FindObjectOfType", ex);
		}
		return null;
	}

	private void Describe()
	{
		Diag.Add("타입: " + GameBridge.TypeName(LeanType));
		Diag.Add("Instance: " + ((Instance != null) ? Instance.GetType().FullName : "없음"));
		Diag.Add("CurrentLanguage: " + (CurrentLanguage ?? "(null)"));
		try
		{
			FieldInfo[] fields = LeanType.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < fields.Length; i++)
			{
				if (i > 0)
				{
					stringBuilder.Append(", ");
				}
				stringBuilder.Append((!fields[i].IsStatic) ? string.Empty : "static ").Append(fields[i].FieldType.Name).Append(' ')
					.Append(fields[i].Name);
			}
			Diag.Add("필드: " + ((stringBuilder.Length <= 0) ? "(없음)" : stringBuilder.ToString()));
		}
		catch (Exception ex)
		{
			GameBridge.Fail("Lean 필드", ex);
		}
		try
		{
			PropertyInfo[] properties = LeanType.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			StringBuilder stringBuilder2 = new StringBuilder();
			for (int j = 0; j < properties.Length; j++)
			{
				if (properties[j].GetIndexParameters().Length <= 0)
				{
					if (j > 0)
					{
						stringBuilder2.Append(", ");
					}
					stringBuilder2.Append(properties[j].PropertyType.Name).Append(' ').Append(properties[j].Name);
				}
			}
			Diag.Add("프로퍼티: " + ((stringBuilder2.Length <= 0) ? "(없음)" : stringBuilder2.ToString()));
		}
		catch (Exception ex2)
		{
			GameBridge.Fail("Lean 프로퍼티", ex2);
		}
	}

	private void CollectLanguages()
	{
		try
		{
			object obj = ((Instance == null) ? null : GameBridge.Member(Instance, "languages"));
			if (obj == null)
			{
				obj = GameBridge.StaticMember(LeanType, "languages");
			}
			if (obj == null)
			{
				obj = GameBridge.Member(Instance, "Languages");
			}
			if (!(obj is IEnumerable enumerable))
			{
				return;
			}
			int num = 0;
			foreach (object item in enumerable)
			{
				if (item != null)
				{
					string text = BestString(item, 1);
					if (!string.IsNullOrEmpty(text) && !Languages.Contains(text))
					{
						Languages.Add(text);
					}
					if (++num > 40)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("Lean 언어 목록", ex);
		}
	}

	internal int Dump()
	{
		Texts.Clear();
		if (LeanType == null)
		{
			return 0;
		}
		string[] array = new string[4] { "CurrentTranslations", "currentTranslations", "tempTranslations", "CurrentTokens" };
		for (int i = 0; i < array.Length; i++)
		{
			ReadDictionary(SafeMember(Instance, array[i]));
			if (Texts.Count > 0)
			{
				Method = array[i];
				return Texts.Count;
			}
		}
		try
		{
			object obj = GameBridge.InvokeStatic(LeanType, "UpdateTranslations");
			if (obj != null)
			{
				Diag.Add("UpdateTranslations() 호출");
			}
		}
		catch
		{
		}
		for (int j = 0; j < array.Length; j++)
		{
			ReadDictionary(SafeMember(Instance, array[j]));
			if (Texts.Count > 0)
			{
				Method = array[j] + " (갱신 후)";
				return Texts.Count;
			}
		}
		string[] array2 = new string[4] { "phrases", "Phrases", "prefabs", "Prefabs" };
		for (int k = 0; k < array2.Length; k++)
		{
			ReadPhrases(SafeMember(Instance, array2[k]));
			if (Texts.Count > 0)
			{
				Method = array2[k];
				return Texts.Count;
			}
		}
		WalkDictionaries(Instance, 0, new List<object>());
		if (Texts.Count > 0)
		{
			Method = "graph";
		}
		return Texts.Count;
	}

	private object SafeMember(object target, string name)
	{
		try
		{
			object obj = ((target == null) ? null : GameBridge.Member(target, name));
			if (obj != null)
			{
				return obj;
			}
			return GameBridge.StaticMember(LeanType, name);
		}
		catch
		{
			return null;
		}
	}

	private void ReadDictionary(object dictObj)
	{
		if (!(dictObj is IDictionary dictionary))
		{
			return;
		}
		try
		{
			IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
			int num = 0;
			while (enumerator.MoveNext())
			{
				string text = enumerator.Key as string;
				if (!string.IsNullOrEmpty(text))
				{
					string text2 = TextOf(enumerator.Value);
					if (text2 != null)
					{
						Texts[text] = text2;
					}
					if (++num > 500000)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("currentTranslations 순회", ex);
		}
	}

	private void ReadPhrases(object phrasesObj)
	{
		if (!(phrasesObj is IEnumerable enumerable))
		{
			return;
		}
		try
		{
			int num = 0;
			foreach (object item in enumerable)
			{
				if (item == null)
				{
					continue;
				}
				string text = KeyOf(item);
				if (!string.IsNullOrEmpty(text))
				{
					string text2 = PickLanguage(item);
					if (text2 != null)
					{
						Texts[text] = text2;
					}
					if (++num > 500000)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("phrases 순회", ex);
		}
	}

	private string PickLanguage(object phrase)
	{
		object obj = null;
		foreach (MemberInfo item in GameBridge.Members(phrase.GetType(), includeStatic: true, includeInstance: true))
		{
			object obj2 = GameBridge.ReadMember(phrase, item);
			if (obj2 == null || obj2 is string || !(obj2 is IEnumerable))
			{
				continue;
			}
			obj = obj2;
			break;
		}
		if (obj == null)
		{
			return TextOf(phrase);
		}
		string text = null;
		try
		{
			int num = 0;
			foreach (object item2 in (IEnumerable)obj)
			{
				if (item2 == null)
				{
					continue;
				}
				if (item2 is string)
				{
					if (text == null)
					{
						text = (string)item2;
					}
					continue;
				}
				string text2 = LanguageOf(item2);
				string text3 = TextOf(item2);
				if (text3 != null)
				{
					if (text == null)
					{
						text = text3;
					}
					if (!string.IsNullOrEmpty(CurrentLanguage) && text2 != null && string.Compare(text2, CurrentLanguage, StringComparison.OrdinalIgnoreCase) == 0)
					{
						return text3;
					}
					if (++num > 200)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("번역 항목 순회", ex);
		}
		return text;
	}

	private void WalkDictionaries(object obj, int depth, List<object> seen)
	{
		if (obj == null || depth > 2 || seen.Count > 200)
		{
			return;
		}
		for (int i = 0; i < seen.Count; i++)
		{
			if (object.ReferenceEquals(seen[i], obj))
			{
				return;
			}
		}
		seen.Add(obj);
		if (obj is IDictionary dictObj)
		{
			ReadDictionary(dictObj);
		}
		else
		{
			if (obj is string || obj.GetType().IsPrimitive)
			{
				return;
			}
			foreach (MemberInfo item in GameBridge.Members(obj.GetType(), includeStatic: false, includeInstance: true))
			{
				object obj2;
				try
				{
					obj2 = GameBridge.ReadMember(obj, item);
				}
				catch
				{
					continue;
				}
				if (obj2 != null && !(obj2 is string) && (!(obj2 is IEnumerable) || obj2 is IDictionary))
				{
					if (obj2 is IDictionary)
					{
						ReadDictionary(obj2);
					}
					else if (!obj2.GetType().IsPrimitive && (!(obj2 is Object) || depth < 1))
					{
						WalkDictionaries(obj2, depth + 1, seen);
					}
				}
			}
		}
	}

	private static string KeyOf(object phrase)
	{
		foreach (MemberInfo item in GameBridge.Members(phrase.GetType(), includeStatic: true, includeInstance: true))
		{
			string text = item.Name.ToLower();
			if (text.IndexOf("name") >= 0 || text.IndexOf("key") >= 0)
			{
				object obj;
				try
				{
					obj = GameBridge.ReadMember(phrase, item);
				}
				catch
				{
					continue;
				}
				string text2 = obj as string;
				if (!string.IsNullOrEmpty(text2))
				{
					return text2;
				}
			}
		}
		Object val = (Object)((phrase is Object) ? phrase : null);
		if (val != (Object)null && !string.IsNullOrEmpty(val.name))
		{
			return val.name;
		}
		return null;
	}

	private string LanguageOf(object item)
	{
		foreach (MemberInfo item2 in GameBridge.Members(item.GetType(), includeStatic: true, includeInstance: true))
		{
			string text = item2.Name.ToLower();
			if (text.IndexOf("lang") >= 0 || text.IndexOf("name") >= 0)
			{
				object obj;
				try
				{
					obj = GameBridge.ReadMember(item, item2);
				}
				catch
				{
					continue;
				}
				string text2 = obj as string;
				if (!string.IsNullOrEmpty(text2))
				{
					return text2;
				}
			}
		}
		return null;
	}

	private string TextOf(object item)
	{
		return DeepText(item, 0);
	}

	private string DeepText(object item, int depth)
	{
		if (item == null || depth > 3)
		{
			return null;
		}
		if (item is string result)
		{
			return result;
		}
		if (item.GetType().IsPrimitive)
		{
			return null;
		}
		string text = null;
		string text2 = null;
		List<object> list = new List<object>();
		foreach (MemberInfo item2 in GameBridge.Members(item.GetType(), includeStatic: true, includeInstance: true))
		{
			object obj;
			try
			{
				obj = GameBridge.ReadMember(item, item2);
			}
			catch
			{
				continue;
			}
			if (obj == null)
			{
				continue;
			}
			if (obj is string text3)
			{
				if (text3.Length == 0)
				{
					continue;
				}
				string text4 = item2.Name.ToLower();
				if (text4.IndexOf("name") < 0 && text4.IndexOf("lang") < 0 && text4.IndexOf("key") < 0)
				{
					if (text4.IndexOf("text") >= 0 || text4.IndexOf("value") >= 0 || text4.IndexOf("data") >= 0)
					{
						text = text3;
						break;
					}
					if (text2 == null || text3.Length > text2.Length)
					{
						text2 = text3;
					}
				}
			}
			else if (obj is IEnumerable)
			{
				list.Add(obj);
			}
			else if (!(obj is Object) && !obj.GetType().IsPrimitive)
			{
				list.Add(obj);
			}
		}
		if (text != null)
		{
			return text;
		}
		if (text2 != null)
		{
			return text2;
		}
		for (int i = 0; i < list.Count && i < 40; i++)
		{
			object obj3 = list[i];
			if (obj3 is IEnumerable enumerable2)
			{
				int num = 0;
				try
				{
					foreach (object item3 in enumerable2)
					{
						string text5 = DeepText(item3, depth + 1);
						if (!string.IsNullOrEmpty(text5) && (text2 == null || text5.Length > text2.Length))
						{
							text2 = text5;
						}
						if (++num > 60)
						{
							break;
						}
					}
				}
				catch
				{
				}
			}
			else
			{
				string text6 = DeepText(obj3, depth + 1);
				if (!string.IsNullOrEmpty(text6) && (text2 == null || text6.Length > text2.Length))
				{
					text2 = text6;
				}
			}
		}
		return text2;
	}

	private static string BestString(object obj, int depth)
	{
		if (obj == null)
		{
			return null;
		}
		if (obj is string result)
		{
			return result;
		}
		if (depth < 0)
		{
			return null;
		}
		foreach (MemberInfo item in GameBridge.Members(obj.GetType(), includeStatic: false, includeInstance: true))
		{
			object obj2;
			try
			{
				obj2 = GameBridge.ReadMember(obj, item);
			}
			catch
			{
				continue;
			}
			string text = obj2 as string;
			if (!string.IsNullOrEmpty(text))
			{
				return text;
			}
		}
		return null;
	}

	internal bool SetLanguage(object resolver, string lang)
	{
		if (resolver == null || string.IsNullOrEmpty(lang))
		{
			return false;
		}
		try
		{
			GameBridge.Invoke(resolver, "SetLang", lang);
			return true;
		}
		catch (Exception ex)
		{
			GameBridge.Fail("SetLang", ex);
			return false;
		}
	}

	internal string DumpText()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("# Lean 문구 테이블 · ").Append(Method).Append(" · 언어 ")
			.Append(CurrentLanguage)
			.Append("\n");
		return stringBuilder.ToString();
	}
}
