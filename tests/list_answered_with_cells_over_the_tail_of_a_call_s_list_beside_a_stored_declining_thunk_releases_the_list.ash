// expect: used! 9 14 11 490 2000
// A function answers cells over the tail and the head of a list it was given, and another hands it a
// list a call returned. The list is kept whole behind the answer, and its owner goes to the caller,
// which releases it after the last read, by name, through a function value and once per turn.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Cell(List(Str))
    | Mix(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Cell(js) ->
            js
            |> Ashes.Text.join("")
            |> Ashes.Text.byteLength
        | Mix(s, js) ->
            Ashes.Text.byteLength(s) + Ashes.Text.byteLength(Ashes.Text.join("")(js))
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let tails xs =
    match xs with
        | x :: rest -> [Cell(rest), Mix(x)(rest)]
        | [] -> []

let own n =
    []
    |> churn(n)
    |> tails

let both n =
    (let names = churn(n)([])
    in Cell(names) :: tails(names))

let through f n = f(n)

let recursive turns i n sum =
    if i == n
    then sum
    else
        turns(i + 1)(n)(sum + total(own(4))(0) + total(through(both)(3))(0) + total([]
        |> churn(i % 3)
        |> tails)(0))

let a = own(5)

let b = both(5)

let c =
    []
    |> churn(6)
    |> tails

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total(a)(0)) + " " + Ashes.Text.fromInt(total(b)(0)) + " " + Ashes.Text.fromInt(total(c)(0)) + " " + Ashes.Text.fromInt(turns(0)(30)(0)) + " " + Ashes.Text.fromInt(noise))
