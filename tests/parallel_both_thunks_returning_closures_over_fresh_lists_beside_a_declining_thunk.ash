// expect: 47 54 33 1000
// A sequential `both` whose thunks return constructors holding closures over fresh counted lists
// (left, right and a tuple of a closure and a list) owns both results as a tuple literal does; the
// closures are applied after 1,000 further allocations. An unused declining helper sits beside them.
import Ashes.Task.Parallel
type Action =
    | Action(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let right =
    Ashes.Task.Parallel.both(given (v) -> 2)(given (v) ->
        let names = churn(5)([])
        in
            Action(given (x) -> x + sumLen(names) * 7))

let left =
    Ashes.Task.Parallel.both(given (v) ->
        let names = churn(6)([])
        in
            Action(given (x) -> x + sumLen(names) * 8))(given (v) -> 3)

let pairs =
    Ashes.Task.Parallel.both(given (v) ->
        let names = churn(3)([])
        in
            (Action(given (x) -> x + sumLen(names) * 10), names))(given (v) -> 1)

let thunk f x =
    given (_u) -> f(x)

let noise = churn(1000)([])

match (right, left, pairs) with
    | ((_, Action(f)), (Action(g), _), ((Action(h), ns), _)) ->
        Ashes.IO.print(Ashes.Text.fromInt(f(12)) + " " + Ashes.Text.fromInt(g(6)) + " " + Ashes.Text.fromInt(h(0) + sumLen(ns)) + " " + Ashes.Text.fromInt(sumLen(noise)))
