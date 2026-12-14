using Mangle.Ast;

namespace Mangle.Symbols;

/// <summary>Helpers for constructing and inspecting type expressions.</summary>
public static class TypeExprs
{
    public const bool Debug = false;

    /// <summary>True if c is a base type expression. /foo is not.</summary>
    public static bool IsBaseTypeExpression(Constant c) =>
        c.Equals(Constant.AnyBound) ||
        c.Equals(Constant.BotBound) ||
        c.Equals(Constant.Float64Bound) ||
        c.Equals(Constant.NumberBound) ||
        c.Equals(Constant.StringBound) ||
        c.Equals(Constant.BytesBound);

    private static ApplyFn NewTypeExpr(FunctionSym op, params BaseTerm[] args) => new(op, args);

    private static FunctionSym? TypeOp(BaseTerm typeExpr) => typeExpr is ApplyFn f ? f.Function : null;

    private static IReadOnlyList<BaseTerm>? TypeArgs(BaseTerm typeExpr) =>
        typeExpr is ApplyFn f ? f.Args : null;

    public static ApplyFn NewPairType(BaseTerm left, BaseTerm right) => NewTypeExpr(Symbols.PairType, left, right);

    public static ApplyFn NewTupleType(params BaseTerm[] parts) => NewTypeExpr(Symbols.TupleType, parts);

    public static ApplyFn NewOptionType(BaseTerm elem) => NewTypeExpr(Symbols.OptionType, elem);

    public static ApplyFn NewListType(BaseTerm elem) => NewTypeExpr(Symbols.ListType, elem);

    public static ApplyFn NewMapType(BaseTerm keyType, BaseTerm valueType) => NewTypeExpr(Symbols.MapType, keyType, valueType);

    /// <summary>Wraps a label-type pair inside a StructType: fn:optional(/foo, /string).</summary>
    public static ApplyFn NewOpt(BaseTerm label, BaseTerm tpe) => NewTypeExpr(Symbols.Optional, label, tpe);

    public static ApplyFn NewStructType(params BaseTerm[] args) => NewTypeExpr(Symbols.StructType, args);

    /// <summary>Res &lt;- Arg1, ..., ArgN.</summary>
    public static ApplyFn NewFunType(BaseTerm res, params BaseTerm[] args) =>
        NewTypeExpr(Symbols.FunType, [res, .. args]);

    public static ApplyFn NewRelType(params BaseTerm[] args) => NewTypeExpr(Symbols.RelType, args);

    public static ApplyFn NewUnionType(params BaseTerm[] elems) => NewTypeExpr(Symbols.UnionType, elems);

    public static ApplyFn NewSingletonType(Constant d) => NewTypeExpr(Symbols.SingletonType, d);

    /// <summary>A type named in honor of George Boole.</summary>
    public static ApplyFn BoolType() =>
        NewUnionType(NewSingletonType(Constant.TrueConstant), NewSingletonType(Constant.FalseConstant));

    /// <summary>Constructs a tagged union type from alternating tags and struct types.</summary>
    public static ApplyFn NewTaggedUnionType(Constant tagField, params BaseTerm[] variantPairs)
    {
        var args = new List<BaseTerm>(1 + variantPairs.Length) { tagField };
        args.AddRange(variantPairs);
        return NewTypeExpr(Symbols.TaggedUnionType, args.ToArray());
    }

    public static bool IsTaggedUnionTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Symbol == Symbols.TaggedUnionType.Symbol;

    public static bool TryGetTaggedUnionTagField(BaseTerm tpe, out Constant tagField, out string? error)
    {
        IReadOnlyList<BaseTerm>? args = TypeArgs(tpe);
        if (args is null || args.Count < 3)
        {
            tagField = Constant.AnyBound;
            error = $"not a tagged union type expression: {tpe}";
            return false;
        }
        if (args[0] is not Constant c)
        {
            tagField = Constant.AnyBound;
            error = $"tag field is not a constant: {args[0]}";
            return false;
        }
        tagField = c;
        error = null;
        return true;
    }

    public static Constant TaggedUnionTagField(BaseTerm tpe)
    {
        if (!TryGetTaggedUnionTagField(tpe, out Constant c, out string? error))
        {
            throw new MangleException(error!);
        }
        return c;
    }

    public static bool TryGetTaggedUnionVariants(BaseTerm tpe, out List<Constant> tags, out List<BaseTerm> types, out string? error)
    {
        tags = new List<Constant>();
        types = new List<BaseTerm>();
        IReadOnlyList<BaseTerm>? args = TypeArgs(tpe);
        if (args is null || args.Count < 3 || args.Count % 2 != 1)
        {
            error = $"not a tagged union type expression: {tpe}";
            return false;
        }
        int n = (args.Count - 1) / 2;
        for (int i = 0; i < n; i++)
        {
            if (args[1 + 2 * i] is not Constant c)
            {
                error = $"variant tag is not a constant: {args[1 + 2 * i]}";
                return false;
            }
            tags.Add(c);
            types.Add(args[2 + 2 * i]);
        }
        error = null;
        return true;
    }

    public static (IReadOnlyList<Constant> Tags, IReadOnlyList<BaseTerm> Types) TaggedUnionVariants(BaseTerm tpe)
    {
        if (!TryGetTaggedUnionVariants(tpe, out List<Constant> tags, out List<BaseTerm> types, out string? error))
        {
            throw new MangleException(error!);
        }
        return (tags, types);
    }

    /// <summary>
    /// Expands a TaggedUnionType into the equivalent union of struct types.
    /// </summary>
    public static ApplyFn ExpandTaggedUnionType(BaseTerm tpe)
    {
        if (!TryExpandTaggedUnionType(tpe, out ApplyFn? expanded, out string? error))
        {
            throw new MangleException(error!);
        }
        return expanded!;
    }

    public static bool TryExpandTaggedUnionType(BaseTerm tpe, out ApplyFn? expanded, out string? error)
    {
        expanded = null;
        if (!TryGetTaggedUnionTagField(tpe, out Constant tagField, out error) ||
            !TryGetTaggedUnionVariants(tpe, out List<Constant> tags, out List<BaseTerm> structTypes, out error))
        {
            return false;
        }
        var alternatives = new BaseTerm[tags.Count];
        for (int i = 0; i < tags.Count; i++)
        {
            IReadOnlyList<BaseTerm> variantArgs = TypeArgs(structTypes[i]) ?? [];
            var structArgs = new List<BaseTerm>(2 + variantArgs.Count)
            {
                tagField,
                NewSingletonType(tags[i]),
            };
            structArgs.AddRange(variantArgs);
            alternatives[i] = NewStructType(structArgs.ToArray());
        }
        expanded = NewUnionType(alternatives);
        error = null;
        return true;
    }

    /// <summary>
    /// Like <see cref="TryExpandTaggedUnionType"/> but uses /name for the tag
    /// field type, which is compatible with the bounds checker's inference.
    /// </summary>
    public static bool TryExpandTaggedUnionForBounds(BaseTerm tpe, out ApplyFn? expanded, out string? error)
    {
        expanded = null;
        if (!TryGetTaggedUnionTagField(tpe, out Constant tagField, out error) ||
            !TryGetTaggedUnionVariants(tpe, out _, out List<BaseTerm> structTypes, out error))
        {
            return false;
        }
        var alternatives = new BaseTerm[structTypes.Count];
        for (int i = 0; i < structTypes.Count; i++)
        {
            IReadOnlyList<BaseTerm> variantArgs = TypeArgs(structTypes[i]) ?? [];
            var structArgs = new List<BaseTerm>(2 + variantArgs.Count)
            {
                tagField,
                Constant.NameBound,
            };
            structArgs.AddRange(variantArgs);
            alternatives[i] = NewStructType(structArgs.ToArray());
        }
        expanded = NewUnionType(alternatives);
        error = null;
        return true;
    }

    public static bool IsListTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Equals(Symbols.ListType);

    public static bool IsMapTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Equals(Symbols.MapType);

    public static bool IsStructTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Symbol == Symbols.StructType.Symbol;

    public static bool IsFunTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Symbol == Symbols.FunType.Symbol;

    public static bool IsUnionTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Symbol == Symbols.UnionType.Symbol;

    public static bool IsRelTypeExpression(BaseTerm tpe) =>
        TypeOp(tpe) is { } op && op.Symbol == Symbols.RelType.Symbol;

    public static BaseTerm ListTypeArg(BaseTerm tpe)
    {
        if (Debug && !IsListTypeExpression(tpe))
        {
            throw new MangleException($"not a list type expression: {tpe}");
        }
        return TypeArgs(tpe)![0];
    }

    public static (BaseTerm KeyType, BaseTerm ValueType) MapTypeArgs(BaseTerm tpe)
    {
        if (Debug && !IsMapTypeExpression(tpe))
        {
            throw new MangleException($"not a map type expression: {tpe}");
        }
        IReadOnlyList<BaseTerm> args = TypeArgs(tpe)!;
        return (args[0], args[1]);
    }

    /// <summary>True if an argument of fn:Struct is an optional field.</summary>
    public static bool IsOptional(BaseTerm structElem) =>
        structElem is ApplyFn opt && opt.Function.Symbol == Symbols.Optional.Symbol;

    /// <summary>Returns the required type arguments of a StructType.</summary>
    public static IReadOnlyList<BaseTerm> StructTypeRequiredArgs(BaseTerm tpe)
    {
        if (Debug && !IsStructTypeExpression(tpe))
        {
            throw new MangleException($"not a struct type expression: {tpe}");
        }
        var required = new List<BaseTerm>();
        foreach (BaseTerm arg in TypeArgs(tpe) ?? [])
        {
            if (!IsOptional(arg))
            {
                required.Add(arg);
            }
        }
        return required;
    }

    /// <summary>Returns the optional type arguments of a StructType.</summary>
    public static IReadOnlyList<BaseTerm> StructTypeOptionalArgs(BaseTerm tpe)
    {
        if (Debug && !IsStructTypeExpression(tpe))
        {
            throw new MangleException($"not a struct type expression: {tpe}");
        }
        var optional = new List<BaseTerm>();
        foreach (BaseTerm arg in TypeArgs(tpe) ?? [])
        {
            if (IsOptional(arg))
            {
                optional.Add(arg);
            }
        }
        return optional;
    }

    /// <summary>Returns the field type for a given field.</summary>
    public static BaseTerm StructTypeField(BaseTerm tpe, Constant field)
    {
        if (IsTaggedUnionTypeExpression(tpe))
        {
            return StructTypeField(ExpandTaggedUnionType(tpe), field);
        }
        if (IsUnionTypeExpression(tpe))
        {
            IReadOnlyList<BaseTerm> src = UnionTypeArgs(tpe);
            var alternatives = new List<BaseTerm>();
            foreach (BaseTerm s in src)
            {
                try
                {
                    alternatives.Add(StructTypeField(s, field));
                }
                catch (MangleException)
                {
                    // Field is absent from this alternative.
                }
            }
            if (alternatives.Count == 1)
            {
                return alternatives[0];
            }
            return NewUnionType(alternatives.ToArray());
        }
        if (Debug && !IsStructTypeExpression(tpe))
        {
            throw new MangleException($"not a struct type expression: {tpe}");
        }
        IReadOnlyList<BaseTerm> elems = TypeArgs(tpe)!;
        for (int i = 0; i < elems.Count; i++)
        {
            BaseTerm arg = elems[i];
            BaseTerm key = IsOptional(arg) ? ((ApplyFn)arg).Args[0] : arg;
            if (key.Equals(field))
            {
                if (IsOptional(arg))
                {
                    return ((ApplyFn)arg).Args[1];
                }
                i++;
                return elems[i];
            }
        }
        throw new MangleException($"no field {field} in {tpe}");
    }

    /// <summary>Returns the result type of a function type.</summary>
    public static BaseTerm FunTypeResult(BaseTerm tpe)
    {
        if (Debug && !IsFunTypeExpression(tpe))
        {
            throw new MangleException($"not a function type expression: {tpe}");
        }
        return TypeArgs(tpe)![0];
    }

    /// <summary>Returns the argument types of a function type.</summary>
    public static IReadOnlyList<BaseTerm> FunTypeArgs(BaseTerm tpe)
    {
        if (Debug && !IsFunTypeExpression(tpe))
        {
            throw new MangleException($"not a function type expression: {tpe}");
        }
        return TypeArgs(tpe)!.Skip(1).ToList();
    }

    /// <summary>Returns the type arguments of a UnionType.</summary>
    public static IReadOnlyList<BaseTerm> UnionTypeArgs(BaseTerm tpe)
    {
        if (Debug && !IsUnionTypeExpression(tpe))
        {
            throw new MangleException($"not a union type expression: {tpe}");
        }
        return TypeArgs(tpe) ?? [];
    }

    /// <summary>Given T, removes S from a union type {..., S, ...} if S &lt;: T.</summary>
    public static BaseTerm RemoveFromUnionType(BaseTerm tpeToRemove, BaseTerm unionTpe)
    {
        if (Debug && !IsUnionTypeExpression(unionTpe))
        {
            throw new MangleException($"not a union type expression: {unionTpe}");
        }
        var newArgs = new List<BaseTerm>();
        foreach (BaseTerm arg in TypeArgs(unionTpe) ?? [])
        {
            if (Symbols.SetConforms(null, arg, tpeToRemove))
            {
                continue;
            }
            newArgs.Add(arg);
        }
        return NewUnionType(newArgs.ToArray());
    }

    /// <summary>Returns the type arguments of a RelType.</summary>
    public static IReadOnlyList<BaseTerm> RelTypeArgs(BaseTerm tpe)
    {
        if (Debug && !IsRelTypeExpression(tpe))
        {
            throw new MangleException($"not a relation type expression: {tpe}");
        }
        return TypeArgs(tpe) ?? [];
    }

    private static List<BaseTerm> RelTypesFromDecl(Decl decl)
    {
        if (decl.Bounds.Count == 0)
        {
            throw new MangleException($"no bound decls in {decl}");
        }
        var relTypes = new List<BaseTerm>(decl.Bounds.Count);
        foreach (BoundDecl boundDecl in decl.Bounds)
        {
            relTypes.Add(NewRelType(boundDecl.Bounds.ToArray()));
        }
        return relTypes;
    }

    /// <summary>Converts a list of relation-type bounds to a union of relation types.</summary>
    public static BaseTerm RelTypeFromAlternatives(IReadOnlyList<BaseTerm> alternatives)
    {
        if (alternatives.Count == 1)
        {
            return alternatives[0];
        }
        return NewUnionType(alternatives.ToArray());
    }

    /// <summary>Converts bounds to a relation type expression.</summary>
    public static BaseTerm RelTypeExprFromDecl(Decl decl) => RelTypeFromAlternatives(RelTypesFromDecl(decl));

    /// <summary>Converts a relation type expression to a list of alternative relation types.</summary>
    public static IReadOnlyList<BaseTerm> RelTypeAlternatives(BaseTerm relTypeExpr)
    {
        if (IsUnionTypeExpression(relTypeExpr))
        {
            return UnionTypeArgs(relTypeExpr);
        }
        return [relTypeExpr];
    }

    /// <summary>Returns a type context containing all type vars bound to /any.</summary>
    public static Dictionary<Variable, BaseTerm> GetTypeContext(BaseTerm typeExpr)
    {
        var typeCtx = new Dictionary<Variable, BaseTerm>();
        var typeVars = new HashSet<Variable>();
        AstTerms.AddVars(typeExpr, typeVars);
        foreach (Variable v in typeVars)
        {
            typeCtx[v] = Constant.AnyBound;
        }
        return typeCtx;
    }

    internal static BaseTerm ExpandTupleType(IReadOnlyList<BaseTerm> args)
    {
        BaseTerm res = NewPairType(args[^2], args[^1]);
        for (int j = args.Count - 3; j >= 0; j--)
        {
            res = NewPairType(args[j], res);
        }
        return res;
    }
}
