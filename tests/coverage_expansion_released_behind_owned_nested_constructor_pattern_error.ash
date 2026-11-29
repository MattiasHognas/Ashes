// expect: @104A(B(C(c4,_,d4,),b4,),a4,E(e4,),):guarded0 @103A(B(C(c3,_,d3,),b3,),a3,E(e3,),):guarded0 @102A(B(C(c2,_,d2,),b2,),a2,E(e2,),):guarded0 @101A(B(C(c1,_,d1,),b1,),a1,E(e1,),):guarded0
// The error a function owning its result builds holds a constructor pattern nested three levels
// deep, with a list of sub-patterns at each level. The expansion is released at the end of its let
// and the whole pattern is read afterwards, after other allocations.
import Ashes.Collection.List.append
import Ashes.Collection.List.reverse
type TextSpan =
    | start: Int
    | end: Int

type Pattern =
    | PatternAt(TextSpan, Pattern)
    | PatternEmptyList
    | PatternVar(Str)
    | PatternWildcard
    | PatternCons(Pattern, Pattern)
    | PatternTuple(List(Pattern))
    | PatternConstructor(Str, List(Pattern))
    | PatternRecord(Str, List((Str, Pattern)))
    | PatternAs(Pattern, Str)
    | PatternOr(List(Pattern))
    | PatternInt(Int)
    | PatternString(Str)
    | PatternRune(Int)
    | PatternBool(Bool)

type ConstructorInferenceDefinition =
    | name: Str
    | fieldNames: List(Str)

let recursive resolveConstructorBinding (name: Str) (environment: List(ConstructorInferenceDefinition)) =
    match environment with
        | [] -> None
        | definition :: rest ->
            if definition.name == name
            then Some(definition)
            else resolveConstructorBinding(name)(rest)

let recursive coverageLength items (acc: Int) =
    match items with
        | [] -> acc
        | _ :: rest -> coverageLength(rest)(acc + 1)

let recursive coverageWildcards (count: Int) acc =
    if count <= 0
    then acc
    else coverageWildcards(count - 1)(PatternWildcard :: acc)

let recursive coverageReplaceAt patterns (index: Int) replacement acc =
    match patterns with
        | [] -> reverse(acc)
        | pattern :: rest ->
            if index == 0
            then coverageReplaceAt(rest)(index - 1)(replacement)(replacement :: acc)
            else coverageReplaceAt(rest)(index - 1)(replacement)(pattern :: acc)

let recursive coverageFieldIndex (fieldName: Str) (fieldNames: List(Str)) (index: Int) =
    match fieldNames with
        | [] -> None
        | candidate :: rest ->
            if candidate == fieldName
            then Some(index)
            else coverageFieldIndex(fieldName)(rest)(index + 1)

let recursive coveragePlaceRecordFields (fields: List((Str, Pattern))) (fieldNames: List(Str)) positional =
    match fields with
        | [] -> positional
        | (fieldName, fieldPattern) :: rest ->
            match coverageFieldIndex(fieldName)(fieldNames)(0) with
                | Some(index) ->
                    []
                    |> coverageReplaceAt(positional)(index)(fieldPattern)
                    |> coveragePlaceRecordFields(rest)(fieldNames)
                | None -> coveragePlaceRecordFields(rest)(fieldNames)(positional)

let recursive coverageExpandPattern pattern environment =
    match pattern with
        | PatternAt(_span, inner) -> coverageExpandPattern(inner)(environment)
        | PatternOr(alternatives) -> coverageExpandAlternatives(alternatives)(environment)([])
        | PatternAs(inner, _name) -> coverageExpandPattern(inner)(environment)
        | PatternCons(head, tail) ->
            coverageConsCombinations(coverageCombineChildren([head, tail])(environment))([])
        | PatternTuple(elements) ->
            coverageTupleCombinations(coverageCombineChildren(elements)(environment))([])
        | PatternConstructor(name, patterns) ->
            coverageConstructorCombinations(name)(coverageCombineChildren(patterns)(environment))([])
        | PatternRecord(name, fields) ->
            match resolveConstructorBinding(name)(environment) with
                | Some(ConstructorInferenceDefinition { fieldNames = fieldNames }) ->
                    match fieldNames with
                        | [] -> [pattern]
                        | _ ->
                            let positional =
                                []
                                |> coverageWildcards(coverageLength(fieldNames)(0))
                                |> coveragePlaceRecordFields(fields)(fieldNames)
                            in
                                coverageConstructorCombinations(name)(coverageCombineChildren(positional)(environment))([])
                | None -> [pattern]
        | other -> [other]
and coverageExpandAlternatives alternatives environment acc =
    match alternatives with
        | [] -> acc
        | alternative :: rest ->
            environment
            |> coverageExpandPattern(alternative)
            |> append(acc)
            |> coverageExpandAlternatives(rest)(environment)
and coverageCombineChildren children environment =
    match children with
        | [] -> [[]]
        | child :: rest ->
            coverageProduct(coverageExpandPattern(child)(environment))(coverageCombineChildren(rest)(environment))([])
and coverageProduct heads (tails: List(List(Pattern))) acc =
    match heads with
        | [] -> acc
        | head :: rest ->
            []
            |> coveragePrefixAll(head)(tails)
            |> append(acc)
            |> coverageProduct(rest)(tails)
and coveragePrefixAll head (tails: List(List(Pattern))) acc =
    match tails with
        | [] -> reverse(acc)
        | tail :: rest -> coveragePrefixAll(head)(rest)((head :: tail) :: acc)
and coverageConsCombinations (combinations: List(List(Pattern))) acc =
    match combinations with
        | [] -> reverse(acc)
        | (head :: tail :: []) :: rest -> coverageConsCombinations(rest)(PatternCons(head)(tail) :: acc)
        | _ :: rest -> coverageConsCombinations(rest)(acc)
and coverageTupleCombinations (combinations: List(List(Pattern))) acc =
    match combinations with
        | [] -> reverse(acc)
        | elements :: rest -> coverageTupleCombinations(rest)(PatternTuple(elements) :: acc)
and coverageConstructorCombinations (name: Str) (combinations: List(List(Pattern))) acc =
    match combinations with
        | [] -> reverse(acc)
        | arguments :: rest -> coverageConstructorCombinations(name)(rest)(PatternConstructor(name)(arguments) :: acc)

let recursive coverageAtSpan (span: TextSpan) (patterns: List(Pattern)) =
    match patterns with
        | [] -> []
        | pattern :: rest -> PatternAt(TextSpan(start = span.start + 100, end = span.end + 200))(pattern) :: coverageAtSpan(span)(rest)

let coverageExpandArmPattern pattern environment =
    match pattern with
        | PatternAt(span, inner) ->
            environment
            |> coverageExpandPattern(inner)
            |> coverageAtSpan(span)
        | other -> coverageExpandPattern(other)(environment)

let recursive coverageExpandCases cases environment acc =
    match cases with
        | [] -> reverse(acc)
        | (pattern, body, guard) :: rest ->
            acc
            |> coverageExpandedArms(coverageExpandArmPattern(pattern)(environment))(body)(guard)
            |> coverageExpandCases(rest)(environment)
and coverageExpandedArms patterns body guard acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> coverageExpandedArms(rest)(body)(guard)((pattern, body, guard) :: acc)

let recursive describe (pattern: Pattern) =
    match pattern with
        | PatternAt(TextSpan { start = s }, inner) -> "@" + Ashes.Text.fromInt(s) + describe(inner)
        | PatternEmptyList -> "[]"
        | PatternVar(name) -> name
        | PatternWildcard -> "_"
        | PatternCons(head, tail) -> describe(head) + "::" + describe(tail)
        | PatternConstructor(name, arguments) -> name + "(" + describeAll(arguments) + ")"
        | _ -> "?"
and describeAll (patterns: List(Pattern)) =
    match patterns with
        | [] -> ""
        | pattern :: rest -> describe(pattern) + "," + describeAll(rest)

type Problem =
    | ProblemAt(Pattern, Problem)
    | Unreachable(Str)

let locatedAtPattern (pattern: Pattern) (problem: Problem) =
    match pattern with
        | PatternAt(_span, _inner) -> ProblemAt(pattern)(problem)
        | _ -> problem

let show error =
    match error with
        | Some(ProblemAt(pattern, Unreachable(message))) -> describe(pattern) + ":" + message
        | _ -> "none"

let recursive firstGuarded cases =
    match cases with
        | [] -> None
        | (pattern, _body, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Unreachable("guarded")
                    |> locatedAtPattern(pattern)
                    |> Some
                | None -> firstGuarded(rest)

let coverageError cases environment =
    (let expanded = coverageExpandCases(cases)(environment)([])
    in
        match firstGuarded(expanded) with
            | Some(problem) -> Some(problem)
            | None -> None)

let leaf (name: Str) (n: Int) = PatternVar(name + Ashes.Text.fromInt(n))

let makeCases (n: Int) =
    [(PatternEmptyList, n, None), ([PatternConstructor("B")([PatternConstructor("C")([leaf("c")(n), PatternWildcard, leaf("d")(n)]), leaf("b")(n)]), leaf("a")(n), PatternConstructor("E")([leaf("e")(n)])]
    |> PatternConstructor("A")
    |> PatternAt(TextSpan(start = n, end = n)), n + 1, Some(n))]

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)(PatternVar("noise" + Ashes.Text.fromInt(k)) :: acc)

let probe (n: Int) =
    (let err =
        coverageError(makeCases(n))([ConstructorInferenceDefinition(name = "Item", fieldNames = ["name", "weight"])])
    in
        let junk =
            coverageLength(noise(50)([]))(0)
        in show(err) + Ashes.Text.fromInt(junk - 50))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + " ")

""
|> loop(4)
|> Ashes.IO.print
