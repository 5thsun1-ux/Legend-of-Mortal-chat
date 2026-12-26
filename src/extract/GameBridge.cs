using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal static class GameBridge
{
	private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	internal static readonly List<string> Trace = new List<string>();

	private static readonly string[] SkipAssemblyPrefixes = new string[12]
	{
		"mscorlib", "System", "netstandard", "Mono.", "Unity", "UnityEngine", "BepInEx", "0Harmony", "Microsoft", "nunit",
		"Newtonsoft", "JetBrains"
	};

	private static MethodInfo _loadAll;

	private static MethodInfo _load;

	private static MethodInfo _findAll;

	internal static void Note(string s)
	{
		if (Trace.Count < 4000)
		{
			Trace.Add(s);
		}
	}

	internal static void Fail(string what, Exception ex)
	{
		if (ex == null)
		{
			Note("! " + what + ": (예외 없음)");
			return;
		}
		Note("! " + what + " -> " + ex.GetType().Name + ": " + ex.Message);
	}

	internal static object InvokeStatic(Type t, string method, params object[] args)
	{
		if (t == null)
		{
			return null;
		}
		int num = ((args != null) ? args.Length : 0);
		MethodInfo[] methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			if (methodInfo.Name != method || !methodInfo.IsStatic)
			{
				continue;
			}
			ParameterInfo[] parameters = methodInfo.GetParameters();
			if (parameters.Length == num)
			{
				try
				{
					return methodInfo.Invoke(null, args);
				}
				catch (Exception ex)
				{
					Fail("InvokeStatic " + method, ex);
				}
			}
		}
		return null;
	}

	internal static Type FindType(string fullName)
	{
		try
		{
			Type type = Type.GetType(fullName, throwOnError: false);
			if (type != null)
			{
				return type;
			}
		}
		catch
		{
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			try
			{
				Type type2 = assemblies[i].GetType(fullName, throwOnError: false);
				if (type2 != null)
				{
					return type2;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	internal static bool SkipAssembly(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return true;
		}
		for (int i = 0; i < SkipAssemblyPrefixes.Length; i++)
		{
			if (name.Length >= SkipAssemblyPrefixes[i].Length && string.CompareOrdinal(name, 0, SkipAssemblyPrefixes[i], 0, SkipAssemblyPrefixes[i].Length) == 0)
			{
				return true;
			}
		}
		return false;
	}

	internal static Type FindTypeBySimpleName(string simpleName)
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		Type type = null;
		for (int i = 0; i < assemblies.Length; i++)
		{
			string name;
			try
			{
				name = assemblies[i].GetName().Name;
			}
			catch
			{
				continue;
			}
			if (SkipAssembly(name))
			{
				continue;
			}
			Type[] types;
			try
			{
				types = assemblies[i].GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				types = ex.Types;
			}
			catch (Exception ex2)
			{
				Fail("GetTypes " + name, ex2);
				continue;
			}
			foreach (Type type2 in types)
			{
				if (!(type2 == null) && !(type2.Name != simpleName))
				{
					if (type2.Namespace != null && type2.Namespace.StartsWith("Mortal", StringComparison.Ordinal))
					{
						return type2;
					}
					if (type == null)
					{
						type = type2;
					}
				}
			}
		}
		return type;
	}

	internal static Assembly AssemblyOf(Type t)
	{
		return (!(t == null)) ? t.Assembly : null;
	}

	internal static object StaticMember(Type t, string name)
	{
		if (t == null)
		{
			return null;
		}
		try
		{
			PropertyInfo property = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (property != null && property.GetIndexParameters().Length == 0)
			{
				return property.GetValue(null, null);
			}
		}
		catch
		{
		}
		try
		{
			FieldInfo field = t.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field.GetValue(null);
			}
		}
		catch
		{
		}
		try
		{
			FieldInfo[] fields = t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			for (int i = 0; i < fields.Length; i++)
			{
				if (string.Equals(fields[i].Name, name, StringComparison.OrdinalIgnoreCase))
				{
					return fields[i].GetValue(null);
				}
			}
			PropertyInfo[] properties = t.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			for (int j = 0; j < properties.Length; j++)
			{
				if (properties[j].GetIndexParameters().Length == 0 && string.Equals(properties[j].Name, name, StringComparison.OrdinalIgnoreCase))
				{
					MethodInfo getMethod = properties[j].GetGetMethod(nonPublic: true);
					if (getMethod != null && getMethod.IsStatic)
					{
						return properties[j].GetValue(null, null);
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	internal static object Instance(Type t)
	{
		object obj = StaticMember(t, "Instance");
		if (obj != null)
		{
			return obj;
		}
		obj = StaticMember(t, "instance");
		if (obj != null)
		{
			return obj;
		}
		return StaticMember(t, "_instance");
	}

	internal static object Member(object target, string name)
	{
		if (target == null || name == null)
		{
			return null;
		}
		Type type = target.GetType();
		try
		{
			PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (property != null && property.GetIndexParameters().Length == 0)
			{
				return property.GetValue(target, null);
			}
		}
		catch
		{
		}
		try
		{
			FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field.GetValue(target);
			}
		}
		catch
		{
		}
		try
		{
			FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			for (int i = 0; i < fields.Length; i++)
			{
				if (string.Equals(fields[i].Name, name, StringComparison.OrdinalIgnoreCase))
				{
					return fields[i].GetValue((!fields[i].IsStatic) ? target : null);
				}
			}
			PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			for (int j = 0; j < properties.Length; j++)
			{
				if (properties[j].GetIndexParameters().Length <= 0 && string.Equals(properties[j].Name, name, StringComparison.OrdinalIgnoreCase))
				{
					MethodInfo getMethod = properties[j].GetGetMethod(nonPublic: true);
					if (!(getMethod == null))
					{
						return properties[j].GetValue((!getMethod.IsStatic) ? target : null, null);
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	internal static object AnyMember(object target, Type staticType, string[] names)
	{
		for (int i = 0; i < names.Length; i++)
		{
			object obj = ((target == null) ? StaticMember(staticType, names[i]) : Member(target, names[i]));
			if (obj != null)
			{
				return obj;
			}
		}
		return null;
	}

	internal static bool HasMember(Type t, string name)
	{
		return t != null && (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) != null || t.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) != null);
	}

	internal static object Invoke(object target, string method, params object[] args)
	{
		if (target == null)
		{
			return null;
		}
		Type type = target.GetType();
		MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			if (methodInfo.Name != method)
			{
				continue;
			}
			ParameterInfo[] parameters = methodInfo.GetParameters();
			if (parameters.Length == args.Length)
			{
				try
				{
					return methodInfo.Invoke(target, args);
				}
				catch
				{
				}
			}
		}
		return null;
	}

	internal static string CallString(object resolver, string method, string arg)
	{
		if (resolver == null || arg == null)
		{
			return null;
		}
		try
		{
			object obj = Invoke(resolver, method, arg);
			return obj as string;
		}
		catch
		{
			return null;
		}
	}

	internal static List<MemberInfo> Members(Type t, bool includeStatic, bool includeInstance)
	{
		List<MemberInfo> list = new List<MemberInfo>();
		BindingFlags bindingFlags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic;
		if (includeStatic)
		{
			bindingFlags |= BindingFlags.Static;
		}
		if (includeInstance)
		{
			bindingFlags |= BindingFlags.Instance;
		}
		Type type = t;
		int num = 0;
		while (type != null && type != typeof(object) && num < 8)
		{
			try
			{
				FieldInfo[] fields = type.GetFields(bindingFlags);
				for (int i = 0; i < fields.Length; i++)
				{
					list.Add(fields[i]);
				}
				PropertyInfo[] properties = type.GetProperties(bindingFlags);
				for (int j = 0; j < properties.Length; j++)
				{
					if (properties[j].GetIndexParameters().Length == 0)
					{
						list.Add(properties[j]);
					}
				}
			}
			catch
			{
			}
			type = type.BaseType;
			num++;
		}
		return list;
	}

	internal static object ReadMember(object target, MemberInfo m)
	{
		try
		{
			FieldInfo fieldInfo = m as FieldInfo;
			if (fieldInfo != null)
			{
				return fieldInfo.GetValue((!fieldInfo.IsStatic) ? target : null);
			}
			PropertyInfo propertyInfo = m as PropertyInfo;
			if (propertyInfo != null)
			{
				MethodInfo getMethod = propertyInfo.GetGetMethod(nonPublic: true);
				if (getMethod == null)
				{
					return null;
				}
				return propertyInfo.GetValue((!getMethod.IsStatic) ? target : null, null);
			}
		}
		catch
		{
		}
		return null;
	}

	internal static List<string> TryKeys(object container, int cap)
	{
		if (container == null)
		{
			return null;
		}
		try
		{
			if (container is IDictionary dictionary)
			{
				List<string> list = new List<string>();
				IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
				while (enumerator.MoveNext())
				{
					if (enumerator.Key is string item)
					{
						list.Add(item);
					}
					if (list.Count >= cap)
					{
						break;
					}
				}
				return list;
			}
		}
		catch
		{
		}
		try
		{
			object obj2 = Member(container, "Keys");
			if (obj2 is IEnumerable enumerable)
			{
				List<string> list2 = new List<string>();
				foreach (object item4 in enumerable)
				{
					if (item4 is string item2)
					{
						list2.Add(item2);
					}
					if (list2.Count >= cap)
					{
						break;
					}
				}
				return list2;
			}
		}
		catch
		{
		}
		try
		{
			if (container is IEnumerable enumerable2)
			{
				List<string> list3 = new List<string>();
				foreach (object item5 in enumerable2)
				{
					if (item5 != null)
					{
						object obj4 = Member(item5, "Key");
						if (obj4 is string item3)
						{
							list3.Add(item3);
						}
						if (list3.Count >= cap)
						{
							break;
						}
					}
				}
				if (list3.Count > 0)
				{
					return list3;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	internal static List<string> TryValues(object container, int cap)
	{
		if (container == null)
		{
			return null;
		}
		try
		{
			if (container is IDictionary dictionary)
			{
				List<string> list = new List<string>();
				IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
				while (enumerator.MoveNext())
				{
					if (enumerator.Value is string item)
					{
						list.Add(item);
					}
					if (list.Count >= cap)
					{
						break;
					}
				}
				return list;
			}
		}
		catch
		{
		}
		return null;
	}

	internal static string ValueForKey(object container, string key)
	{
		if (container == null || key == null)
		{
			return null;
		}
		try
		{
			if (container is IDictionary dictionary && dictionary.Contains(key))
			{
				return dictionary[key] as string;
			}
		}
		catch
		{
		}
		return null;
	}

	internal static int? Count(object container)
	{
		if (container == null)
		{
			return null;
		}
		try
		{
			if (container is ICollection collection)
			{
				return collection.Count;
			}
		}
		catch
		{
		}
		try
		{
			object obj2 = Member(container, "Count");
			if (obj2 is int)
			{
				return (int)obj2;
			}
		}
		catch
		{
		}
		return null;
	}

	internal static Object[] LoadAll(string path)
	{
		try
		{
			if (_loadAll == null)
			{
				_loadAll = typeof(Resources).GetMethod("LoadAll", new Type[1] { typeof(string) });
			}
			if (_loadAll == null)
			{
				Note("Resources.LoadAll(string) 오버로드 없음");
				return (Object[])(object)new Object[0];
			}
			object obj = _loadAll.Invoke(null, new object[1] { path });
			Object[] array = obj as Object[];
			if (array == null)
			{
				Note("Resources.LoadAll(" + path + ") 결과 null");
			}
			return (Object[])(((object)array) ?? ((object)new Object[0]));
		}
		catch (Exception ex)
		{
			Fail("Resources.LoadAll " + path, ex);
			return (Object[])(object)new Object[0];
		}
	}

	internal static Object[] FindObjectsAll(Type t)
	{
		try
		{
			if (_findAll == null)
			{
				_findAll = typeof(Resources).GetMethod("FindObjectsOfTypeAll", new Type[1] { typeof(Type) });
			}
			if (_findAll == null)
			{
				Note("Resources.FindObjectsOfTypeAll 없음");
				return (Object[])(object)new Object[0];
			}
			Object[] array = _findAll.Invoke(null, new object[1] { t }) as Object[];
			return (Object[])(((object)array) ?? ((object)new Object[0]));
		}
		catch (Exception ex)
		{
			Fail("FindObjectsOfTypeAll " + ((!(t == null)) ? t.Name : "?"), ex);
			return (Object[])(object)new Object[0];
		}
	}

	internal static Object[] FindObjectsAllGeneric(Type t)
	{
		try
		{
			MethodInfo[] methods = typeof(Resources).GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				if (!(methodInfo.Name != "FindObjectsOfTypeAll") && methodInfo.IsGenericMethodDefinition && methodInfo.GetGenericArguments().Length == 1 && methodInfo.GetParameters().Length == 0)
				{
					MethodInfo methodInfo2 = methodInfo.MakeGenericMethod(t);
					if (!(methodInfo2.Invoke(null, null) is Array array))
					{
						return (Object[])(object)new Object[0];
					}
					Object[] array2 = (Object[])(object)new Object[array.Length];
					for (int j = 0; j < array.Length; j++)
					{
						ref Object reference = ref array2[j];
						object value = array.GetValue(j);
						reference = (Object)((value is Object) ? value : null);
					}
					return array2;
				}
			}
		}
		catch (Exception ex)
		{
			Fail("FindObjectsOfTypeAll<T>", ex);
		}
		return (Object[])(object)new Object[0];
	}

	internal static string FirstString(object o, string preferHint)
	{
		if (o == null)
		{
			return null;
		}
		if (o is string result)
		{
			return result;
		}
		string text = null;
		foreach (MemberInfo item in Members(o.GetType(), includeStatic: true, includeInstance: true))
		{
			object obj;
			try
			{
				obj = ReadMember(o, item);
			}
			catch
			{
				continue;
			}
			string text2 = obj as string;
			if (!string.IsNullOrEmpty(text2))
			{
				if (preferHint != null && item.Name.ToLower().IndexOf(preferHint) >= 0)
				{
					return text2;
				}
				if (text == null)
				{
					text = text2;
				}
			}
		}
		return text;
	}

	internal static Object LoadOne(string path)
	{
		try
		{
			if (_load == null)
			{
				_load = typeof(Resources).GetMethod("Load", new Type[1] { typeof(string) });
			}
			if (_load == null)
			{
				return null;
			}
			object obj = _load.Invoke(null, new object[1] { path });
			return (Object)((obj is Object) ? obj : null);
		}
		catch
		{
			return null;
		}
	}

	internal static string Describe(object v)
	{
		if (v == null)
		{
			return "null";
		}
		if (v is string s)
		{
			return "\"" + Clip(s, 120) + "\"";
		}
		if (v is bool || v is int || v is long || v is float || v is double || v is short || v is byte)
		{
			return v.ToString();
		}
		Type type = v.GetType();
		if (type.IsEnum)
		{
			return type.Name + "." + v.ToString();
		}
		return "<" + type.FullName + ">";
	}

	internal static string Clip(string s, int max)
	{
		if (s == null)
		{
			return string.Empty;
		}
		if (s.Length <= max)
		{
			return s;
		}
		return s.Substring(0, max) + "...(" + s.Length + "자)";
	}

	internal static string TypeName(Type t)
	{
		if (t == null)
		{
			return "null";
		}
		return t.FullName;
	}

	internal static string Prefix(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		int num = key.IndexOf('/');
		if (num <= 0)
		{
			return key;
		}
		return key.Substring(0, num);
	}

	internal static string Rest(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		int num = key.IndexOf('/');
		if (num < 0 || num + 1 >= key.Length)
		{
			return string.Empty;
		}
		return key.Substring(num + 1);
	}
}
