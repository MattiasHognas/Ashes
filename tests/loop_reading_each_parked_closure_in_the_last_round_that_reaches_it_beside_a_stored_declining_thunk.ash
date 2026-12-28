// expect: used!<12345<123113|<12343111|<12+110
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let churn (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.byteLength

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Str) -> u + joinAll("")(xs))

let recursive rotate (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (w: Str -> Str) (seen: Int) =
    if i <= 0
    then w("<") + Ashes.Text.fromInt(seen)
    else
        let next = mk(i % 5 + 1)
        in
            let n =
                churn(1000) + Ashes.Text.byteLength(w("-"))
            in
                rotate(i - 1)(b)(c)(next)(given (u) -> a(u) + c(u))(seen + n % 7)

type St =
    | St(Str -> Str, Int)

let recursive older (i: Int) (st: St) (old: St) (w: Str -> Str) (seen: Int) =
    if i <= 0
    then w("<") + Ashes.Text.fromInt(seen)
    else
        let next = mk(i % 5 + 1)
        in
            let n =
                churn(1000) + Ashes.Text.byteLength(w("-"))
            in
                older(i - 1)(St(next)(i))(st)(given (u) ->
                    match old with
                        | St(g, k) -> g(u) + Ashes.Text.fromInt(k))(seen + n % 7)

let recursive shift (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (d: Str -> Str) (e: Str -> Str) (w: Str -> Str) (seen: Int) =
    if i <= 0
    then w("<") + Ashes.Text.fromInt(seen)
    else
        let next = mk(i % 5 + 1)
        in
            let n =
                churn(1000) + Ashes.Text.byteLength(w("-"))
            in
                shift(i - 1)(next)(a)(b)(c)(d)(given (u) -> e(u) + "+")(seen + n % 7)

let rotated =
    usedThunk(0) + rotate(40)(mk(1))(mk(2))(mk(3))(mk(4))(0)

let aged =
    older(40)(St(mk(1))(0))(St(mk(2))(0))(mk(3))(0)

let shifted =
    shift(40)(mk(1))(mk(2))(mk(3))(mk(4))(mk(5))(mk(1))(0)

Ashes.IO.print(rotated + "|" + aged + "|" + shifted)
