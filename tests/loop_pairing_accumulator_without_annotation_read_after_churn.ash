// expect: 2:name-long-enough-8/1:var-long-enough-7|1000
// The pairs built from a fresh list released right after the call are kept and read after a
// thousand further allocations: each pair holds its own reference to the matched part.
type Sem =
    | SVar(Str)
    | SNamed(Int, Str, List(Sem))

let recursive pairUp quantified typeArguments reversed =
    match (quantified, typeArguments) with
        | ((variableId, _name) :: quantifiedTail, argument :: argumentTail) ->
            pairUp(
                quantifiedTail,
                argumentTail,
                (variableId, argument) :: reversed
            )
        | _ -> reversed

let render s =
    match s with
        | SNamed(_, n, _) -> n
        | SVar(n) -> n

let recursive show pairs =
    match pairs with
        | [] -> ""
        | (id, s) :: [] -> Ashes.Text.fromInt(id) + ":" + render(s)
        | (id, s) :: rest -> Ashes.Text.fromInt(id) + ":" + render(s) + "/" + show(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("junk-" + Ashes.Text.fromInt(n) :: acc)

let fresh i = [SVar("var-long-enough-" + Ashes.Text.fromInt(i)), SNamed(i)("name-long-enough-" + Ashes.Text.fromInt(i + 1))([SVar("x")])]

let kept =
    pairUp([(1, "a"), (2, "b")])(fresh(7))([])

let junk = churn(1000)([])

show(kept) + "|" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) |> Ashes.IO.print
