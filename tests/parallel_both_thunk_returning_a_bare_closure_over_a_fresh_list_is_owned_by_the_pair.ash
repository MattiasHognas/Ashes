// expect: 47 1000
// A sequential `both` whose right thunk returns a bare closure over a fresh counted list owns it as
// a tuple literal does; the closure is applied after 1,000 further allocations.
import Ashes.Task.Parallel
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
            given (x) -> x + sumLen(names) * 7)

let noise = churn(1000)([])

match right with
    | (_, f) ->
        Ashes.IO.print(Ashes.Text.fromInt(f(12)) + " " + Ashes.Text.fromInt(sumLen(noise)))
