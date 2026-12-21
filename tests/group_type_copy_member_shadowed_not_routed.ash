// expect: @104a4::rest:guarded|@4a4::rest:guarded @103a3::rest:guarded|@3a3::rest:guarded @102a2::rest:guarded|@2a2::rest:guarded @101a1::rest:guarded|@1a1::rest:guarded
// A local binding shadows a member of a generic recursive group: calls that name the group member
// route to the group copy, calls that name the local binding call it, never the copy.
import Ashes.Collection.List.reverse
type Pattern =
    | PVar(Str)
    | PCons(Pattern, Pattern)
    | PAt(Int, Pattern)

let recursive describe (pattern: Pattern) =
    match pattern with
        | PVar(name) -> name
        | PCons(head, tail) -> describe(head) + "::" + describe(tail)
        | PAt(s, inner) -> "@" + Ashes.Text.fromInt(s) + describe(inner)

let recursive copyPattern pattern =
    match pattern with
        | PAt(s, inner) ->
            inner
            |> copyPattern
            |> PAt(s + 100)
        | PCons(head, tail) ->
            tail
            |> copyPattern
            |> PCons(copyPattern(head))
        | other -> other

let recursive expandCases cases acc =
    match cases with
        | [] -> reverse(acc)
        | (pattern, guard) :: rest ->
            acc
            |> pushOne(copyPattern(pattern))(guard)
            |> expandCases(rest)
and pushOne p g acc = (p, g) :: acc

let show error =
    match error with
        | Some(render) -> render(Unit)
        | None -> "none"

let recursive firstGuarded cases =
    match cases with
        | [] -> None
        | (pattern, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Some(given (u: Unit) -> describe(pattern) + ":guarded")
                | None -> firstGuarded(rest)

let coverageError cases =
    (let expanded = expandCases(cases)([])
    in
        match firstGuarded(expanded) with
            | Some(render) -> Some(render)
            | None -> None)

let shadowedError cases =
    (let expandCases items acc =
        match acc with
            | [] -> items
            | _ -> reverse(acc)
    in
        let expanded = expandCases(cases)([])
        in
            match firstGuarded(expanded) with
                | Some(render) -> Some(render)
                | None -> None)

let makeCases (n: Int) =
    [(PVar("e"), None), (PVar("rest")
    |> PCons(PVar("a" + Ashes.Text.fromInt(n)))
    |> PAt(n), Some(n))]

let probe (n: Int) =
    (n |> makeCases |> coverageError |> show) + "|" + (n |> makeCases |> shadowedError |> show)

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + " ")

""
|> loop(4)
|> Ashes.IO.print
