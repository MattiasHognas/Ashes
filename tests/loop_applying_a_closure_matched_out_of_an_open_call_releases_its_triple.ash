// A loop applies the closure a generic function matched out of the triple another function made: the triple and the stage behind it are released each round.
// expect: word9word15.word9word4;word6word10.word9word3;word3word5.word9word2;11
let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let pairs (xs: List(Str)) =
    given (i: Int) ->
        given (u: Int) ->
            (xs, tx(i), given (v: Int) -> joined(xs) + tx(v))

let kept =
    ([tx(600)], tx(601), given (v: Int) -> tx(v + 1))

let fixed (i: Int) =
    given (u: Int) -> kept

let third f (i: Int) =
    match f(i)(2) with
        | (_, _, g) -> g

let recursive lp (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        let xs = [tx(i * 3), tx(i * 5)]
        in
            lp(i - 1)(acc + third(pairs(xs))(i)(9) + third(fixed)(i)(i) + ";")

let once xs (i: Int) =
    8
    |> third(pairs(xs))(i)
    |> Ashes.Text.byteLength

Ashes.IO.print(lp(3)("") + Ashes.Text.fromInt(once([tx(1)])(2)))
