// expect: used!0;1:<a1/b1/x/<a1/b1/y/;2:<a1/b1/x/<a1/b1/y/<a2/b2/x/<a2/b2/y/;n=200000;lit:<a7/b7/x/<a8/b8/z/;1000
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive render (xs: List(Str)) =
    match xs with
        | [] -> ""
        | s :: rest -> s + "/" + render(rest)

let cases (n: Int) = ["b" + Ashes.Text.fromInt(n), "a" + Ashes.Text.fromInt(n)]

let renderer (known: List(Str)) (extra: List(Str)) =
    (let expanded =
        Ashes.Collection.List.append(Ashes.Collection.List.reverse(known))(extra)
    in
        given (prefix) -> prefix + render(expanded))

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> cases
            |> renderer
        in collect(n - 1)(stage(["x"]) :: stage(["y"]) :: acc)

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + callAll(rest)

let recursive count fs =
    match fs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let literal (n: Int) =
    (let stage =
        n
        |> cases
        |> renderer
    in
        [stage(["x"]), renderer(cases(n + 1))(["z"])])

let none = collect(0)([])

let one = collect(1)([])

let two = collect(2)([])

let many =
    []
    |> collect(100000)
    |> count

let lit = literal(7)

let filled = churn(1000)([])

Ashes.IO.print(usedThunk(0) + Ashes.Text.fromInt(count(none)) + ";1:" + callAll(one) + ";2:" + callAll(two) + ";n=" + Ashes.Text.fromInt(many) + ";lit:" + callAll(lit) + ";" + Ashes.Text.fromInt(filled))
