// expect: used!10242/10242/20485/10243/4189127
// A loop's next state is a let-bound join: the round's call result in one arm, the parameter
// itself or a cell built over the parameter's closure in another
// (`let a = match mk(i) with | Ls(js, _) -> (match st with | Ls(_, g) -> Ls(js, g) | o -> o) | o -> o`).
// The name counted as a part of this round's result only, so the back edge released the earlier
// round's result although the parameter handed on was that very value, and the loop returned a
// freed cell. The texts are 10 KB so that a freed one does not keep its content.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let recursive grow s n =
    if n == 0
    then s
    else grow(s + s)(n - 1)

let tx i = "t" + Ashes.Text.fromInt(i) + grow("0123456789")(10)

let mk i =
    if i % 3 == 2
    then
        Ls([tx(i)])(given (k: Int) -> tx(k + i))
    else
        i
        |> tx
        |> Plain

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let recursive self i n st =
    if i == n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> o
                | o -> o
        in self(i + 2)(n)(a)

let recursive ping i n st =
    if i == n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> o
                | o -> o
        in pong(i + 1)(n)(a)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let size v =
    v
    |> show
    |> Ashes.Text.byteLength

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + size(i
        |> mk
        |> self(0)(2 * (i % 7))) + size(900
        |> mk
        |> ping(0)(i % 7)))

let num v =
    v
    |> size
    |> Ashes.Text.fromInt

let a =
    Plain(tx(900))
    |> self(0)(4)
    |> num

let b =
    Plain(tx(900))
    |> ping(0)(3)
    |> num

let c =
    5
    |> mk
    |> self(2)(4)
    |> num

let d =
    1000
    |> mk
    |> ping(0)(12)
    |> num

Ashes.IO.print(usedThunk(Unit) + a + "/" + b + "/" + c + "/" + d + "/" + Ashes.Text.fromInt(rounds(0)(0)))
