// expect: 42 <1<2<3 3
// A generic map whose function returns a closure capturing each element of a fresh list: the closures are read after the list is released and after 1,000 further allocations, beside a used declining helper thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (n: Int) -> n + 1)(41)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(Ashes.Text.fromInt(n % 10) :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzz" :: acc)

let recursive mapg f xs =
    match xs with
        | h :: t -> f(h) :: mapg(f)(t)
        | [] -> []

let mk (x: Str) =
    given (y: Str) -> y + x

let fs =
    []
    |> range(3)
    |> mapg(mk)

let noise = churn(1000)([])

let joined =
    fs |> Ashes.Collection.List.foldLeft(given (s) ->
        given (f) -> s + f("<"))("")

Ashes.IO.print(Ashes.Text.fromInt(usedThunk(0)) + " " + joined + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(fs)))
