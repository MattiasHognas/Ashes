// expect: s8/s11|s9/s12|k;s8/s11|s7/s7|s8;s5/s8|s7/s7|s5;s2/s5|s20p/s20|p;nnnnns60/s63|s63/s63|s4;s6/s9|s8/s8|s6i;s60/s63|s29/s29|w;s20/s23,s21/s24,s23,s26/s29;500
// A closure matched out of the loop's state is called and kept in a new cell, and the cell is an
// element of the pair the loop hands itself. The pair's copy holds references of its own, and the cell
// left one reference to the closure behind on every round.
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "s" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    if i % 4 == 3
    then
        i
        |> tx
        |> Plain
    else
        i + 3
        |> tx
        |> cl
        |> Fn(tx(i))

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let ends st k =
    match k with
        | (a, t) -> show(st) + "|" + show(a) + "|" + t

let recursive written i n st k =
    if i == n
    then ends(st)(k)
    else
        written(i + 1)(n)(mk(i))((match st with
            | Fn(s, f) ->
                Fn(f(Unit))(f)
            | Plain(s) ->
                Fn(s)(given (u: Unit) -> s), tx(i)))

let recursive bound i n st k =
    if i == n
    then ends(st)(k)
    else
        bound(i + 1)(n)(mk(i))(let a =
            match st with
                | Fn(s, f) ->
                    Fn(f(Unit))(f)
                | Plain(s) -> Plain(s)
        in (a, tx(i)))

let recursive walked xs k =
    match xs with
        | [] -> k
        | x :: rest ->
            walked(rest)((match x with
                | Fn(s, f) ->
                    Fn(f(Unit))(f)
                | Plain(s) -> Plain(s), "w"))

let recursive fromPair i n st k =
    if i == n
    then ends(st)(k)
    else
        fromPair(i + 1)(n)(mk(i))((match k with
            | (Fn(s, f), t) -> Fn(f(Unit) + t)(f)
            | (Plain(s), t) -> Plain(t), "p"))

let recursive updated i n st k =
    if i == n
    then ends(st)(k)
    else
        updated(i + 1)(n)(match st with
            | Fn(s, f) -> Fn("n" + s)(f)
            | Plain(s) -> mk(i))((match st with
            | Fn(s, f) ->
                Fn(f(Unit))(f)
            | Plain(s) -> Plain(s), tx(i)))

let recursive nested i n st k =
    if i == n
    then
        match k with
            | (t, (a, u)) -> show(st) + "|" + show(a) + "|" + t + u
    else
        nested(i + 1)(n)(mk(i))((tx(i), (match st with
            | Fn(s, f) ->
                Fn(f(Unit))(f)
            | Plain(s) -> Plain(s), "i")))

let held = [mk(20), mk(21), mk(23), mk(26)]

let shared = mk(60)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let last = walked(held)((mk(30), "e"))

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

[written(0)(0)(mk(8))((mk(9), "k")), written(0)(9)(mk(8))((mk(9), "k")), bound(0)(6)(mk(12))((mk(13), "b")), fromPair(0)(3)(mk(16))((mk(17), "q")), updated(0)(5)(shared)((shared, "u")), nested(0)(7)(mk(32))(("o", (mk(33), "v"))), ends(shared)(last), held
|> Ashes.Collection.List.map(show)
|> Ashes.Text.join(","), Ashes.Text.fromInt(noise)]
|> Ashes.Text.join(";")
|> Ashes.IO.print
