// expect: 12 9 55 6 1000
// Parallel.map inside a function, at a result type no worker can return (closures, or a type
// variable of a generic wrapper), falls back to sequential code. The polymorphic combinator it
// stands for captures the module's helpers, so it is out of that function's scope: a concrete
// result type runs the label-addressed specialization, a type variable the `map` the source named.
// The results are read after 1,000 further allocations.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let recursive sum xs =
    match xs with
        | [] -> 0
        | x :: r -> x + sum(r)

let recursive range lo hi =
    if lo >= hi
    then []
    else lo :: range(lo + 1)(hi)

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let pm f xs = Ashes.Task.Parallel.map(f)(xs)

let pr f xs =
    Ashes.Task.Parallel.reduce(given (a) ->
        given (b) -> a + b)(0)(f)(xs)

let adders n =
    Ashes.Task.Parallel.map(given (x) ->
        given (y) -> x + y)([1, 2, n])

let shifted n =
    n
    |> range(0)
    |> Ashes.Task.Parallel.map(given (x) ->
        given (y) -> x + y)

let doubled =
    pm(given (x) -> x * 2)([1, 2, 3])

let fs = adders(3)

let gs = shifted(10)

let total =
    pr(given (x) -> x)([1, 2, 3])

let noise = churn(1000)([])
in
    Ashes.IO.print(Ashes.Text.fromInt(sum(doubled)) + " " + Ashes.Text.fromInt(applyAll(fs)) + " " + Ashes.Text.fromInt(applyAll(gs)) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(sumLen(noise)))
