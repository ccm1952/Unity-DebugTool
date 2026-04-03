using System.IO;
using UnityEngine;

namespace MiniJson
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;

    public static class DictTool
    {
        public static bool TryGetValue<T>(this IDictionary<string, object> dictionary, string key, out T value)
        {
            object resultObj;
            if (dictionary.TryGetValue(key, out resultObj) && resultObj is T)
            {
                value = (T) resultObj;
                return true;
            }

            value = default(T);
            return false;
        }

        public static int CastValueInt(object o, int defaultValue = 0)
        {
            if (o == null)
            {
                return defaultValue;
            }

            if (o is int)
            {
                return ((int) o);
            }
            else if (o is long)
            {
                return (int) ((long) o);
            }
            else if (o is double)
            {
                return (int) ((double) o);
            }
            else if (o is float)
            {
                return (int) ((float) o);
            }
            else
            {
                int result = defaultValue;
                if (int.TryParse(o.ToString(), out result))
                {
                    return result;
                }
            }

            return defaultValue;
        }

        public static bool CastValueBool(object o, bool defaultValue = false)
        {
            if (o == null)
            {
                return defaultValue;
            }

            if (o is bool)
            {
                return ((bool) o);
            }
            else if (o is int)
            {
                return ((int) o) > 0;
            }
            else if (o is long)
            {
                return (int) ((long) o) > 0;
            }
            else if (o is double)
            {
                return (int) ((double) o) > 0;
            }
            else if (o is float)
            {
                return (int) ((float) o) > 0;
            }
            else
            {
                bool result = defaultValue;
                if (bool.TryParse(o.ToString(), out result))
                {
                    return result;
                }
            }

            return defaultValue;
        }

        public static float CastValueFloat(object o, float defaultValue = 0)
        {
            if (o == null)
            {
                return defaultValue;
            }

            if (o is int)
            {
                return (float) ((int) o);
            }
            else if (o is long)
            {
                return (float) ((long) o);
            }
            else if (o is double)
            {
                return (float) ((double) o);
            }
            else if (o is float)
            {
                return ((float) o);
            }
            else
            {
                float result = defaultValue;
                if (float.TryParse(o.ToString(), out result))
                {
                    return result;
                }
            }

            return defaultValue;
        }

        public static long CastValueLong(object o, long defaultValue = 0)
        {
            if (o == null)
            {
                return defaultValue;
            }

            if (o is int)
            {
                return (long) ((int) o);
            }
            else if (o is long)
            {
                return ((long) o);
            }
            else if (o is double)
            {
                return (long) ((double) o);
            }
            else if (o is float)
            {
                return (long) ((float) o);
            }
            else
            {
                long result = defaultValue;
                if (long.TryParse(o.ToString(), out result))
                {
                    return result;
                }
            }

            return defaultValue;
        }

        public static double CastValueDouble(object o, double defaultValue = 0)
        {
            if (o == null)
            {
                return defaultValue;
            }

            if (o is int)
            {
                return (double) ((int) o);
            }
            else if (o is long)
            {
                return (double) ((long) o);
            }
            else if (o is double)
            {
                return ((double) o);
            }
            else if (o is float)
            {
                return (double) ((float) o);
            }
            else
            {
                double result = defaultValue;
                if (double.TryParse(o.ToString(), out result))
                {
                    return result;
                }
            }

            return defaultValue;
        }


        public static float GetFloat(Dictionary<string, object> dict, string key, float defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return DictTool.CastValueFloat(dict[key], defaultValue);
            }
            else
            {
                return defaultValue;
            }
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return DictTool.CastValueDouble(dict[key], defaultValue);
            }
            else
            {
                return defaultValue;
            }
        }

        public static long GetLong(Dictionary<string, object> dict, string key, long defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return DictTool.CastValueLong(dict[key], defaultValue);
            }
            else
            {
                return defaultValue;
            }
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int defaultValue = 0)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return DictTool.CastValueInt(dict[key], defaultValue);
            }
            else
            {
                return defaultValue;
            }
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return DictTool.CastValueBool(dict[key], defaultValue);
            }
            else
            {
                return defaultValue;
            }
        }

        public static string GetString(Dictionary<string, object> dict, string key, string defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                return dict[key].ToString();
            }

            return defaultValue;
        }

        public static T GetValue<T>(Dictionary<string, object> dict, string key, T defaultValue)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                try
                {
                    return (T) dict[key];
                }
                catch (Exception e)
                {
                    return defaultValue;
                }
            }
            else
            {
                return defaultValue;
            }
        }

        public static bool IsNumber(object o)
        {
            if (o == null) return false;
            return (o is int) || (o is long) || (o is double) || (o is float);
        }

        public static bool IsInteger(string text)
        {
            Regex reg = new Regex("^[0-9]+$");
            Match ma = reg.Match(text);
            return ma.Success;
        }

        public static bool MergeDictAtoDictB(Dictionary<string, object> DictA, Dictionary<string, object> DictB)
        {
            if (DictA == null) return false;
            string[] keys = DictA.Keys.ToArray();
            for (int i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                if (DictA[key] == null) continue;

                if (DictA[key] is Dictionary<string, object>)
                {
                    Dictionary<string, object> valueBDict =
                        DictTool.GetValue<Dictionary<string, object>>(DictB, key, null);
                    //value 类型不同不替换,以 DictB为准
                    if (valueBDict != null)
                    {
                        if (!DictTool.MergeDictAtoDictB(DictA[key] as Dictionary<string, object>, valueBDict))
                            return false;
                        continue;
                    }
                }

                var targetValue = DictA[key];

                if (DictB.TryGetValue(key, out var oldValue))
                {
                    if (IsNumber(oldValue) && !IsNumber(targetValue) || oldValue.GetType() != targetValue.GetType())
                    {
                        object tempValue = null;
                        switch (DictB[key])
                        {
                            case bool _:
                            {
                                if (bool.TryParse(targetValue.ToString(), out var temp))
                                {
                                    tempValue = temp;
                                }

                                break;
                            }

                            case int _:
                            case long _:
                            {
                                if (long.TryParse(targetValue.ToString(), out var temp))
                                {
                                    tempValue = temp;
                                }

                                break;
                            }

                            case float _:
                            case double _:
                            {
                                if (double.TryParse(targetValue.ToString(), out var temp))
                                {
                                    tempValue = temp;
                                }

                                break;
                            }
                        }

                        targetValue = tempValue;
                    }
                }

                if (targetValue != null)
                {
                    DictB[key] = targetValue;
                }
                else
                {
                    Debug.LogError("ConfigMergeError: " + key);
                }
            }

            return true;
        }

        /// <summary>
        ///非覆盖的形式，遇到相同节点则不替换,没有的节点用a的
        /// </summary>
        /// <param name="DictA"></param>
        /// <param name="DictB"></param>
        /// <returns></returns>
        public static void MergeDictAtoBNoCover(Dictionary<string, object> DictA, Dictionary<string, object> DictB)
        {
            if (DictA == null) return;
            // Debug.Log(MiniJSON.Json.Serialize(DictA));
            List<string> keys = new List<string>(DictA.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                if (DictA[key] == null) continue;

                if (DictA[key] is Dictionary<string, object>)
                {
                    Dictionary<string, object> valueBDict =
                        DictTool.GetValue<Dictionary<string, object>>(DictB, key, null);
                    //value 类型不同不替换,以 DictB为准
                    if (valueBDict != null)
                    {
                        MergeDictAtoBNoCover(DictA[key] as Dictionary<string, object>, valueBDict);
                    }
                    else
                    {
                        DictB[key] = DictA[key];
                    }
                }

                //DictB   只有 包含key且和DictA[key]类型相同,条件满足则不merge，其他都merge
                bool hasSameNodeValue = true;
                if (DictB.ContainsKey(key))
                {
                    if (DictB[key] != null)
                    {
                        if (IsNumber(DictB[key])) hasSameNodeValue = IsNumber(DictA[key]);
                        else
                        {
                            Type typeB = DictB[key].GetType();
                            hasSameNodeValue = typeB.Equals(DictA[key].GetType());
                        }
                    }
                    else hasSameNodeValue = false;
                }
                else
                {
                    hasSameNodeValue = false;
                }

                //有的话替换,没有的话添加，已经在底层不为dict的情况
                if (!hasSameNodeValue)
                {
                    DictB[key] = DictA[key];
                }
            }

            return;
        }

        /// <summary>
        /// 深度拷贝Dictionary
        /// https://code.i-harness.com/zh-CN/q/22148
        /// </summary>
        /// <returns>Dictionary</returns>
        /// <param name="dict">要复制的Dictionary</param>
        /// <typeparam name="K">key值类型(必须实现ICloneable接口，Clone函数必须实现深度拷贝)</typeparam>
        /// <typeparam name="V">value值类型(必须实现ICloneable接口，Clone函数必须实现深度拷贝)</typeparam>
        public static Dictionary<K, V> CloneDictionary<K, V>(Dictionary<K, V> dict)
            where K : ICloneable where V : ICloneable
        {
            Dictionary<K, V> newDict = null;

            if (dict != null)
            {
                // If the key and value are value types, just use copy constructor.
                if (((typeof(K).IsValueType || typeof(K) == typeof(string)) &&
                    (typeof(V).IsValueType) || typeof(V) == typeof(string)))
                {
                    newDict = new Dictionary<K, V>(dict);
                }
                else
                {
                    // prepare to clone key or value or both
                    newDict = new Dictionary<K, V>();

                    foreach (KeyValuePair<K, V> kvp in dict)
                    {
                        K key;
                        if (typeof(K).IsValueType || typeof(K) == typeof(string))
                        {
                            key = kvp.Key;
                        }
                        else
                        {
                            key = (K) kvp.Key.Clone();
                        }

                        V value;
                        if (typeof(V).IsValueType || typeof(V) == typeof(string))
                        {
                            value = kvp.Value;
                        }
                        else
                        {
                            value = (V) kvp.Value.Clone();
                        }

                        newDict[key] = value;
                    }
                }
            }

            return newDict;
        }

        //obj to Dictionary<int,int>
        public static Dictionary<int, int> CastObjToIntDict(object o)
        {
            Dictionary<int, int> ret = new Dictionary<int, int>();
            Dictionary<string, object> dict = o as Dictionary<string, object>;
            foreach (KeyValuePair<string, object> keyValue in dict)
            {
                int key = CastValueInt(keyValue.Key);
                int v = CastValueInt(keyValue.Value);
                ret[key] = v;
            }

            return ret;
        }

        public static List<int> CastObjToIntList(object o)
        {
            List<int> ret = new List<int>();
            List<object> list = o as List<object>;
            for (int i = 0; i < list.Count; i++)
            {
                ret.Add(CastValueInt(list[i]));
            }

            return ret;
        }

        public static List<float> CastObjToFloatList(object o)
        {
            List<float> ret = new List<float>();
            List<object> list = o as List<object>;
            for (int i = 0; i < list.Count; i++)
            {
                ret.Add(CastValueFloat(list[i]));
            }

            return ret;
        }
    }
}