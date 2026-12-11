using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;

namespace AstraRepo
{
    /// <summary>
    /// How this plugin reaches R.E.P.O.'s own code: by NAME, at run time (<see cref="GameType"/> for
    /// fields and properties it reads; <see cref="Method"/>, <see cref="Field"/> and <see cref="Call{T}"/>
    /// for the few methods it calls and fields it writes), never by compiling against the game's
    /// assemblies, so a machine without the game builds it. Every lookup is verified against an
    /// installed game by <c>members.tsv</c> (README, "Check the game's names").
    /// <para>R.E.P.O. runs on Unity 6 while this plugin compiles against Unity 2021's API: a member Unity 6
    /// renamed (<c>Rigidbody.velocity</c> is <c>linearVelocity</c> there) is never named in this code.
    /// Velocities are read with <c>GetPointVelocity</c> and changed with <c>AddForce</c>, both in either.</para>
    /// </summary>
    static class Repo
    {
        static readonly List<string> missing = new List<string>();

        /// <summary>Every method and field lookup that missed, once each (the other half of
        /// <see cref="GameType.Missing"/>).</summary>
        public static IReadOnlyList<string> MissingMethods
        {
            get { lock (missing) return missing.ToArray(); }
        }

        internal static void Missed(string what)
        {
            lock (missing)
            {
                if (!missing.Contains(what)) missing.Add(what);
            }
        }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>A method with exactly these parameter types, public or not, or null (recorded in
        /// <see cref="MissingMethods"/>).</summary>
        public static MethodInfo Method(GameType type, string name, bool isStatic, params Type[] parameters)
        {
            MethodInfo m = null;
            try
            {
                m = type.ClrType?.GetMethod(name, (isStatic ? BindingFlags.Static : BindingFlags.Instance) | Any, null, parameters, null);
            }
            catch
            {
                m = null;
            }
            if (m == null) Missed("method " + (type.ClrType?.Name ?? "<missing type>") + "." + name);
            return m;
        }

        /// <summary>An instance field, public or not, or null (recorded): for a value written as well as read.</summary>
        public static FieldInfo Field(GameType type, string name)
        {
            FieldInfo f = null;
            try
            {
                f = type.ClrType?.GetField(name, BindingFlags.Instance | Any);
            }
            catch
            {
                f = null;
            }
            if (f == null) Missed("field " + (type.ClrType?.Name ?? "<missing type>") + "." + name);
            return f;
        }

        /// <summary>Call a method found by <see cref="Method"/>; null, a throw or a wrong result type:
        /// <paramref name="fallback"/>.</summary>
        public static T Call<T>(MethodInfo method, object instance, T fallback, params object[] args)
        {
            if (method == null || (!method.IsStatic && instance == null)) return fallback;
            try
            {
                return method.Invoke(instance, args) is T v ? v : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>Call a method that returns nothing; false when it is missing or threw.</summary>
        public static bool Do(MethodInfo method, object instance, params object[] args)
        {
            if (method == null || (!method.IsStatic && instance == null)) return false;
            try
            {
                method.Invoke(instance, args);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Write a field found by <see cref="Field"/>; false when it is missing or the write threw.</summary>
        public static bool Set(FieldInfo field, object instance, object value)
        {
            if (field == null || instance == null) return false;
            try
            {
                field.SetValue(instance, value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>The elements of a game list (<c>List&lt;GameType&gt;</c>, read as an object), skipping
        /// destroyed Unity objects. Never throws; a null list is empty.</summary>
        public static IEnumerable<UnityEngine.Component> Components(object list)
        {
            if (!(list is IList items)) yield break;
            // A copy: the game may change its list while the caller walks it (between frames only, but the
            // caller may keep the enumerator across a call into the game).
            var copy = new object[items.Count];
            items.CopyTo(copy, 0);
            foreach (var item in copy)
                if (item is UnityEngine.Component c && c != null) yield return c;
        }

        /// <summary>An enum value of the game as its name ("Big", "Extracting"), or null.</summary>
        public static string EnumName(object value) => value is Enum e ? e.ToString() : null;
    }

    /// <summary>
    /// One PARAMETERLESS static method of a game type returning <typeparamref name="T"/>
    /// (<c>SemiFunc.RunIsLevel()</c>…), looked up once. Never throws; a missing method reads as the fallback.
    /// </summary>
    sealed class StaticCall<T>
    {
        readonly MethodInfo method;

        public StaticCall(GameType type, string name)
        {
            method = Repo.Method(type, name, isStatic: true);
            if (method != null && !typeof(T).IsAssignableFrom(method.ReturnType))
            {
                Repo.Missed("method " + type.ClrType?.Name + "." + name + "() returning " + typeof(T).Name);
                method = null;
            }
        }

        public bool Exists => method != null;

        public T Call(T fallback = default) => Repo.Call(method, null, fallback);
    }
}
