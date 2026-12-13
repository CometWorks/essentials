using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ServerPlugin.Ports;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The ports are the narrow seam between the command code and the game, so no public member of
/// them may mention a game type. A game type in a port would make every test that touches the
/// port load the game.
/// </summary>
public sealed class PortsArchitectureTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    [Fact]
    public void No_visible_member_of_a_public_port_type_mentions_a_game_type()
    {
        List<Type> ports = PublicPortTypes();
        Assert.Contains(typeof(IPlayerDirectory), ports);
        Assert.Contains(typeof(IServerAdmin), ports);
        Assert.Contains(typeof(PlayerRecord), ports);
        Assert.Contains(typeof(PlayerLookups), ports);
        Assert.Contains(typeof(EssentialsPorts), ports);
        Assert.Contains(typeof(IBank), ports);
        Assert.Contains(typeof(BankRules), ports);
        Assert.Contains(typeof(IFactionDirectory), ports);
        Assert.Contains(typeof(FactionRecord), ports);
        Assert.Contains(typeof(FactionRules), ports);

        List<string> offenders = new List<string>();
        foreach (Type port in ports)
        {
            foreach (Type used in HeaderTypes(port).Where(IsGameType))
                offenders.Add(port.FullName + " is declared with " + used.FullName);

            foreach (MemberInfo member in port.GetMembers(AllDeclared).Where(IsVisible))
            {
                foreach (Type used in SignatureTypes(member).SelectMany(Expand).Where(IsGameType))
                    offenders.Add(port.FullName + "." + member.Name + " uses " + used.FullName);
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_check_sees_the_types_in_a_port_signature()
    {
        MethodInfo? setLevel = typeof(IServerAdmin).GetMethod(nameof(IServerAdmin.SetPromoteLevel));
        Assert.NotNull(setLevel);

        List<Type> seen = SignatureTypes(setLevel).SelectMany(Expand).ToList();

        Assert.Contains(typeof(MyPromoteLevel), seen);
        Assert.Contains(typeof(ulong), seen);
        Assert.False(IsGameType(typeof(MyPromoteLevel)));
        Assert.False(IsGameType(typeof(string)));
    }

    [Fact]
    public void The_check_sees_through_generic_arguments_and_arrays()
    {
        MethodInfo? online = typeof(IPlayerDirectory).GetMethod(nameof(IPlayerDirectory.OnlinePlayers));
        Assert.NotNull(online);

        List<Type> seen = SignatureTypes(online).SelectMany(Expand).ToList();

        Assert.Contains(typeof(PlayerRecord), seen);
        Assert.Contains(typeof(PlayerRecord), Expand(typeof(PlayerRecord[])));
    }

    private static List<Type> PublicPortTypes()
    {
        Type[] types;
        try
        {
            types = typeof(EssentialsPorts).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>().ToArray();
        }

        return types
            .Where(type =>
                type.IsPublic
                && string.Equals(type.Namespace, "ServerPlugin.Ports", StringComparison.Ordinal)
                && !type.Name.StartsWith("Game", StringComparison.Ordinal)
            )
            .ToList();
    }

    private static bool IsVisible(MemberInfo member) =>
        member switch
        {
            MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
            FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
            PropertyInfo property => property.GetAccessors(true).Any(accessor => IsVisible(accessor)),
            EventInfo evt => evt.GetAddMethod(true) is MethodBase add && IsVisible(add),
            Type nested => nested.IsNestedPublic || nested.IsNestedFamily || nested.IsNestedFamORAssem,
            _ => false,
        };

    private static IEnumerable<Type> HeaderTypes(Type type)
    {
        if (type.BaseType != null)
        {
            foreach (Type used in Expand(type.BaseType))
                yield return used;
        }

        foreach (Type implemented in type.GetInterfaces())
        {
            foreach (Type used in Expand(implemented))
                yield return used;
        }
    }

    private static IEnumerable<Type> SignatureTypes(MemberInfo member)
    {
        switch (member)
        {
            case MethodInfo method:
                yield return method.ReturnType;
                foreach (ParameterInfo parameter in method.GetParameters())
                    yield return parameter.ParameterType;
                break;
            case ConstructorInfo constructor:
                foreach (ParameterInfo parameter in constructor.GetParameters())
                    yield return parameter.ParameterType;
                break;
            case FieldInfo field:
                yield return field.FieldType;
                break;
            case PropertyInfo property:
                yield return property.PropertyType;
                foreach (ParameterInfo parameter in property.GetIndexParameters())
                    yield return parameter.ParameterType;
                break;
            case EventInfo evt when evt.EventHandlerType != null:
                yield return evt.EventHandlerType;
                break;
            default:
                break;
        }
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;

        Type? element = type.GetElementType();
        if (element != null)
        {
            foreach (Type inner in Expand(element))
                yield return inner;
        }

        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                foreach (Type inner in Expand(argument))
                    yield return inner;
            }
        }
    }

    private static bool IsGameType(Type type)
    {
        string assembly = type.Assembly.GetName().Name ?? string.Empty;
        string ns = type.Namespace ?? string.Empty;
        return assembly.StartsWith("Sandbox", StringComparison.Ordinal)
            || assembly.StartsWith("SpaceEngineers", StringComparison.Ordinal)
            || string.Equals(assembly, "VRage.Game.Entity", StringComparison.Ordinal)
            || string.Equals(ns, "VRage.Game.Entity", StringComparison.Ordinal)
            || ns.StartsWith("VRage.Game.Entity.", StringComparison.Ordinal);
    }
}
