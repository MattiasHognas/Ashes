// expect: @104a4::rest:guarded:1 @103a3::rest:guarded:1 @102a2::rest:guarded:1 @101a1::rest:guarded:1
// A member of a generic recursive group is passed as a value, inside the group (through a generic
// identity) and outside it (to a walker): the group copy hands over its own sibling copy, the outside
// read is the generic closure, and both are correct and released.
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

let pick f = f

let recursive expandCases cases acc =
    match cases with
        | [] -> reverse(acc)
        | (pattern, guard) :: rest ->
            acc
            |> pick(pushOne)(copyPattern(pattern))(guard)
            |> expandCases(rest)
and pushOne p g acc = (p, g) :: acc

let recursive countPushed (push: Pattern -> Int -> List((Pattern, Int)) -> List((Pattern, Int))) (n: Int) (acc: List((Pattern, Int))) =
    if n == 0
    then acc
    else
        acc
        |> push(PVar("x"))(n)
        |> countPushed(push)(n - 1)

let pushedLength (n: Int) =
    match countPushed(pushOne)(n)([]) with
        | [] -> 0
        | _ :: _ -> 1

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

let makeCases (n: Int) =
    [(PVar("e"), None), (PVar("rest")
    |> PCons(PVar("a" + Ashes.Text.fromInt(n)))
    |> PAt(n), Some(n))]

let probe (n: Int) =
    (n |> makeCases |> coverageError |> show) + ":" + Ashes.Text.fromInt(pushedLength(n))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + " ")

""
|> loop(4)
|> Ashes.IO.print
