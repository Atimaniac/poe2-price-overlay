using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace Poe2Overlay
{
    /// <summary>Small helpers over JavaScriptSerializer (built into .NET Framework).</summary>
    static class J
    {
        static readonly JavaScriptSerializer Ser = CreateSerializer();

        static JavaScriptSerializer CreateSerializer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 1000;
            return s;
        }

        public static object Parse(string json) { return Ser.DeserializeObject(json); }
        public static string Stringify(object o) { return Ser.Serialize(o); }

        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }

        public static object[] Arr(object o)
        {
            var a = o as object[];
            if (a != null) return a;
            var l = o as System.Collections.ArrayList;
            if (l != null) return l.ToArray();
            return new object[0];
        }

        public static object Get(object o, params string[] path)
        {
            object cur = o;
            foreach (var p in path)
            {
                var d = Obj(cur);
                if (d == null) return null;
                object next;
                if (!d.TryGetValue(p, out next)) return null;
                cur = next;
            }
            return cur;
        }

        public static string Str(object o, params string[] path)
        {
            var v = Get(o, path);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static double? Num(object o, params string[] path)
        {
            var v = Get(o, path);
            if (v == null) return null;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static bool Bool(object o, params string[] path)
        {
            var v = Get(o, path);
            return v is bool && (bool)v;
        }
    }
}
