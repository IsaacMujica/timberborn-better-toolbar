using System;
using System.Reflection;

namespace TimberbornBetterToolbar
{
    // Reads private game members by name. Used only at setup and on player actions, never per frame.
    // A missing member throws with its name, so a game update fails loudly at load instead of misbehaving.
    internal static class Reflect
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        internal static T Get<T>(object target, string name)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var property = type.GetProperty(name, All | BindingFlags.DeclaredOnly);
                if (property != null) return (T)property.GetValue(target);
                var field = type.GetField(name, All | BindingFlags.DeclaredOnly);
                if (field != null) return (T)field.GetValue(target);
            }
            throw new MissingMemberException(target.GetType().FullName, name);
        }

        internal static void Call(object target, string name, params object[] args)
        {
            var method = target.GetType().GetMethod(name, All) ?? throw new MissingMethodException(target.GetType().FullName, name);
            method.Invoke(target, args);
        }
    }
}
