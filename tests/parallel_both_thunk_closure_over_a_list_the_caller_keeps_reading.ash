// expect: 16 10 4 1000
// A sequential `both` whose thunk returns a closure over a list the caller keeps using: the pair owns
// the closure, the caller's list stays alive for its own reads, and both are read after 1,000
// further allocations, inside a function called twice.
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

let mk base =
    Ashes.Task.Parallel.both(given (v) -> sumLen(base))(given (v) ->
        Action(given (x) -> x + sumLen(base)))

let run k =
    (let base = churn(k)([])
    in
        let pair = mk(base)
        in
            let noise = churn(1000)([])
            in
                match pair with
                    | (n, Action(f)) -> (f(12) + n - sumLen(base), sumLen(noise)))

match (run(4), run(1)) with
    | ((a, z), (b, _)) -> Ashes.IO.print(Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b + 8 - 12 + 1) + " " + Ashes.Text.fromInt(4) + " " + Ashes.Text.fromInt(z))
