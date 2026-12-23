// expect: 72 99 77
// A loop conses its closure parameter onto the list it carries and goes on with a new closure, with
// the same one, or with either by parity. The cell holds the parameter with one reference: the
// loop's own is released at the back edge, and every closure, its environment and the string the
// first one captured are released with the list.
import Ashes.IO
import Ashes.Text
let recursive replaced (i: Int) (f: Int -> Str) (held: List(Int -> Str)) =
    if i <= 0
    then held
    else
        replaced(i - 1)(given (k: Int) -> "g" + Ashes.Text.fromInt(k + i))(f :: held)

let recursive kept (i: Int) (f: Int -> Str) (held: List(Int -> Str)) =
    if i <= 0
    then held
    else kept(i - 1)(f)(f :: held)

let recursive mixed (i: Int) (f: Int -> Str) (held: List(Int -> Str)) =
    if i <= 0
    then held
    else
        if i % 2 == 0
        then mixed(i - 1)(f)(f :: held)
        else
            mixed(i - 1)(given (k: Int) -> "m" + Ashes.Text.fromInt(k + i))(f :: held)

let recursive callAll (acc: Str) (fs: List(Int -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(acc + f(1))(rest)

let first (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        given (k: Int) -> t + Ashes.Text.fromInt(k))

let recursive roundsReplaced (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        roundsReplaced(i - 1)(acc + Ashes.Text.length([]
        |> replaced(i % 6)(first(i))
        |> callAll("")))

let recursive roundsKept (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        roundsKept(i - 1)(acc + Ashes.Text.length([]
        |> kept(i % 6)(first(i))
        |> callAll("")))

let recursive roundsMixed (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        roundsMixed(i - 1)(acc + Ashes.Text.length([]
        |> mixed(i % 6)(first(i))
        |> callAll("")))

Ashes.IO.print(Ashes.Text.fromInt(roundsReplaced(12)(0)) + " " + Ashes.Text.fromInt(roundsKept(12)(0)) + " " + Ashes.Text.fromInt(roundsMixed(12)(0)))
