// expect: 1286t7
// `pick` applies the generic `cl` at an open type and is called, so `Unit -> Str` is kept out of
// counted data, and the generic `walk` asks each function of its list for an arena value with a
// list of owners. The functions answer closures they own and did not make: a captured closure,
// the result of a call (`one`), and the argument or the fresh closure `step` returns. Each is
// given an owner on the caller's list, over 200 rounds.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let pick st =
    (let w =
        (Unit
        |> st
        |> cl, st)
    in
        match w with
            | (a, b) ->
                if 1 == 1
                then b
                else a)

let picked =
    7
    |> mk
    |> pick
    |> show

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let recursive walk fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> f(1) :: walk(rest)(acc)

let step i (st: Unit -> Str) =
    match op(i) with
        | Some(x) ->
            if i % 2 == 0
            then
                let s = x(Unit)
                in
                    given (u: Unit) -> s
            else st
        | None -> st

let one (x: Int) = mk(x)

let build n =
    (let st =
        n + 40
        |> mk
        |> step(n)
    in
        let fs =
            [given (x) -> st, given (x) -> step(n + x)(st), one]
        in walk(fs)([]))

let recursive len xs a =
    match xs with
        | [] -> a
        | x :: r ->
            len(r)(a + Ashes.Text.byteLength(show(x)))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + len(build(i % 7))(0))

Ashes.IO.print(Ashes.Text.fromInt(rounds(0)(0)) + picked)
