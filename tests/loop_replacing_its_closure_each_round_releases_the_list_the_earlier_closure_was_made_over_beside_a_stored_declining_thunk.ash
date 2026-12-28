// expect: used! 12 12 15 18 26 3899
// A loop whose closure parameter is made anew each round over a list a call returned. The list
// of the round before last is released at the back edge when no successor reads a parameter that
// can hold a closure (every round, every other round, in a loop run by another loop), and kept
// until the loop returns where a successor may be the parameter itself. 0, 1, 2, 3 and 100,000
// rounds, results read after 1,000 further allocations.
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

let recursive replaced i n f =
    if i == n
    then f
    else
        i
        |> adder(churn(2)([]))
        |> replaced(i + 1)(n)

let recursive alternating i n f =
    if i == n
    then f
    else
        if i % 2 == 0
        then alternating(i + 1)(n)(f)
        else
            i
            |> adder(churn(2)([]))
            |> alternating(i + 1)(n)

let recursive conditional i n f =
    if i == n
    then f
    else
        conditional(i + 1)(n)(if i % 3 == 0
        then f
        else
            adder(churn(2)([]))(i))

let recursive inner i n f =
    if i == n
    then f
    else
        i
        |> adder(churn(2)([]))
        |> inner(i + 1)(n)

let recursive outer i n f =
    if i == n
    then f
    else
        f
        |> inner(0)(i % 5)
        |> outer(i + 1)(n)

let first =
    adder(churn(1)([]))(1)

let run (n: Int) =
    (let a =
        1
        |> adder(churn(1)([]))
        |> replaced(0)(n)
    in
        let c =
            1
            |> adder(churn(1)([]))
            |> alternating(0)(n)
        in
            let d =
                1
                |> adder(churn(1)([]))
                |> conditional(0)(n)
            in
                let e =
                    1
                    |> adder(churn(1)([]))
                    |> outer(0)(n % 300)
                in
                    let pad =
                        []
                        |> churn(1000)
                        |> Ashes.Collection.List.length
                    in Ashes.Text.fromInt(a(1) + c(1) + d(1) + e(1) + pad - 1000))

let recursive repeated (k: Int) (acc: Int) =
    if k <= 0
    then acc
    else repeated(k - 1)(acc + replaced(0)(k % 9)(first)(1) + conditional(0)(k % 9)(first)(1) + alternating(0)(k % 9)(first)(1) + outer(0)(k % 9)(first)(1))

Ashes.IO.print(usedThunk(0) + " " + run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(100000) + " " + Ashes.Text.fromInt(repeated(200)(0)))
