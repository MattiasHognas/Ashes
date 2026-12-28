// expect: used!|t3,t4/z/t2,t3|t2:t3/z/t2:t3|t3|/z/t3,t4|t2:t3/z/t2:t3|t4|785
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Zero

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let last st k =
    match k with
        | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)

// The next state is a constructor over a list of the round.
let recursive over i n st k =
    if i == n
    then last(st)(k)
    else
        let w = ls(i)
        in
            over(i + 1)(n)(Jobs(w))((Zero, given (j: Int) -> show(st)))

// The constructor holds the parts of a matched list; the other arms hand the state on.
let recursive parts i n st k =
    if i == n
    then last(st)(k)
    else
        match ls(i) with
            | s :: js ->
                if i % 2 == 0
                then
                    parts(i + 1)(n)(Two(s)(js))((Name("a"), given (j: Int) -> show(st)))
                else
                    parts(i + 1)(n)(st)((Zero, given (j: Int) -> show(st)))
            | [] ->
                parts(i + 1)(n)(st)((Zero, given (j: Int) -> show(st)))

let first =
    (Zero, given (j: Int) -> "k0")

// The state is answered itself.
let recursive kept i n st k =
    if i == n
    then st
    else
        kept(i + 1)(n)(i
        |> tx
        |> Name)((Zero, given (j: Int) -> show(st)))

let walk n =
    over(0)(n)(1
    |> ls
    |> Jobs)(first) + "|" + parts(0)(n)(Name("s"))(first) + "|" + show(kept(0)(n)(Name("m"))(first))

let recursive rounds i acc =
    if i == 30
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(usedThunk(Unit) + "|" + walk(4) + "|" + walk(5) + "|" + Ashes.Text.fromInt(rounds(0)(0)))
