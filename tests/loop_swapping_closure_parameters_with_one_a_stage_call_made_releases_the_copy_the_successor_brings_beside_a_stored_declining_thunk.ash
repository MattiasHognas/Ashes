// expect: used! 8/17 8/17 8/17 10/15 14/21 7051
// A loop swapping two closure parameters, the second made anew each round by a stage call, in a
// program where another loop captures its closure parameter in a closure of an open type. The
// successor is the counted copy of the call's arena closure and brings its reference to the
// parameter's counted slot. 0, 1, 2, 3 and 100,000 rounds, results read after 1,000 further
// allocations.
// Beside a declining thunk that data keeps.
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

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let adder xs i =
    given (x) -> x + i % 7 + Ashes.Collection.List.length(xs)

let over g xs =
    given (x) -> g(x) % 1000 + Ashes.Collection.List.length(xs)

let recursive capturing i n f =
    if i == n
    then f
    else
        []
        |> churn(2)
        |> over(f)
        |> capturing(i + 1)(n)

let recursive swapping i n f g =
    if i == n
    then (f, g)
    else
        i
        |> adder(churn(2)([]))
        |> swapping(i + 1)(n)(g)

let recursive rotating i n f g h =
    if i == n
    then (f, (g, h))
    else
        i
        |> adder(churn(2)([]))
        |> rotating(i + 1)(n)(g)(h)

let first =
    adder(churn(1)([]))(1)

let swapped (n: Int) =
    match 2
    |> adder(churn(1)([]))
    |> swapping(0)(n)(adder(churn(1)([]))(1)) with
        | (a, b) ->
            let pad =
                []
                |> churn(1000)
                |> Ashes.Collection.List.length
            in a(1) + b(2) + pad - 1000

let rotated (n: Int) =
    match 3
    |> adder(churn(3)([]))
    |> rotating(0)(n)(first)(adder(churn(1)([]))(2)) with
        | (a, (b, c)) ->
            let pad =
                []
                |> churn(1000)
                |> Ashes.Collection.List.length
            in a(1) + b(2) + c(3) + pad - 1000

let recursive repeated (k: Int) (acc: Int) =
    if k <= 0
    then acc
    else repeated(k - 1)(acc + swapped(k % 9) + rotated(k % 7) + capturing(0)(k % 3)(first)(1))

let show (n: Int) =
    Ashes.Text.fromInt(swapped(n)) + "/" + Ashes.Text.fromInt(rotated(n))

Ashes.IO.print(usedThunk(0) + " " + show(0) + " " + show(1) + " " + show(2) + " " + show(3) + " " + show(100000) + " " + Ashes.Text.fromInt(repeated(200)(0)))
