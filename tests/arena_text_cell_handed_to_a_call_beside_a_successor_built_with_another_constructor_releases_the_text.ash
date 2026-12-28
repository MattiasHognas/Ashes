// expect: 5
// A loop builds its next result as one constructor of a type whose first constructor holds a text,
// and in the same round hands a list holding a fresh cell of that first constructor, over a matched
// text, to a call. Every text is released once: nothing stays live at exit.
type Pattern =
    | PatternWildcard
    | PatternVar(Str)
    | PatternConstructor(Str, List(Pattern))
    | PatternTuple(List(Pattern))

type Expr =
    | ExprVar(Str)
    | ExprInt(Int)
    | ExprBool(Bool)
    | ExprString(Str)
    | ExprAdd(Expr, Expr)
    | ExprMultiply(Expr, Expr)
    | ExprCall(Expr, Expr, Bool, Int)
    | ExprQualifiedVar(Str, Str)
    | ExprIf(Expr, Expr, Expr)

type TypeConstructor =
    | name: Str
    | parameters: List(Int)
    | fieldNames: List(Str)

type DerivedPattern =
    | pattern: Pattern
    | fields: List(Str)

let recursive generatedFieldNames prefix count index =
    if index >= count
    then []
    else prefix + "_" + Ashes.Text.fromInt(index) :: generatedFieldNames(prefix)(count)(index + 1)

let recursive wildcardPatterns count =
    if count <= 0
    then []
    else PatternWildcard :: wildcardPatterns(count - 1)

let recursive variablePatterns names =
    match names with
        | [] -> []
        | name :: tail -> PatternVar(name) :: variablePatterns(tail)

let recursive typeCount values =
    match values with
        | [] -> 0
        | _head :: tail -> 1 + typeCount(tail)

let derivedConstructorPattern constructor prefix bindFields =
    match constructor with
        | TypeConstructor { name = name, parameters = parameters, fieldNames = _fieldNames } ->
            if bindFields
            then
                let fields =
                    generatedFieldNames(prefix)(typeCount(parameters))(0)
                in
                    DerivedPattern(pattern = fields
                    |> variablePatterns
                    |> PatternConstructor(name), fields = fields)
            else
                DerivedPattern(pattern = parameters
                |> typeCount
                |> wildcardPatterns
                |> PatternConstructor(name), fields = [])

let recursive applyDerivedTraitCall expression arguments =
    match arguments with
        | [] -> expression
        | head :: tail ->
            applyDerivedTraitCall(ExprCall(expression)(head)(false)(0))(tail)

let derivedTraitCall traitName methodName arguments =
    applyDerivedTraitCall(ExprQualifiedVar(traitName)(methodName))(arguments)

let recursive foldDerivedHash fields result =
    match fields with
        | [] -> result
        | field :: tail ->
            [ExprVar(field)]
            |> derivedTraitCall("Hash")("hash")
            |> ExprAdd(ExprMultiply(result)(ExprInt(16777619)))
            |> foldDerivedHash(tail)

let derivedHashCase constructor index =
    match derivedConstructorPattern(constructor)("__derived_field_" + Ashes.Text.fromInt(index))(true) with
        | DerivedPattern { pattern = pattern, fields = fields } ->
            (pattern, foldDerivedHash(
                fields,
                ExprInt(index + 1)
            ), None)

let recursive derivedHashCases constructors index =
    match constructors with
        | [] -> []
        | constructor :: tail -> derivedHashCase(constructor)(index) :: derivedHashCases(tail)(index + 1)

let recursive makeConstructors (i: Int) acc =
    if i <= 0
    then acc
    else
        makeConstructors(i - 1)(TypeConstructor(name = "C" + Ashes.Text.fromInt(i), parameters = if i % 3 == 0
        then []
        else [i, i + 1], fieldNames = []) :: acc)

let constructors = makeConstructors(5)([])

0
|> derivedHashCases(constructors)
|> Ashes.Collection.List.length
|> Ashes.Text.fromInt
|> Ashes.IO.print
