// expect: 48 13 1000
// A function applies its function parameter and returns the cell it gets, of a type with a function
// field, in a pair. The cell's owner goes to the caller behind the pair, also when the parameter
// returns a cell its own maker still holds. Read after 1,000 further allocations.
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

let app f = f(0)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            Action(given (x) -> x + sumLen(names) * 7)

let run a k =
    match a with
        | Action(f) -> f(k)

let store f = (f(0), 1)

let kept = store(mk)

let own = mk(1)

let shared =
    store(given (_v) -> own)

let noise = churn(1000)([])

let sharedSum =
    match shared with
        | (b, one) -> run(b)(12) + run(own)(0) + one - 84

let text =
    match kept with
        | (a, one) -> Ashes.Text.fromInt(run(a)(12) + one)

Ashes.IO.print(text + " " + Ashes.Text.fromInt(sharedSum) + " " + Ashes.Text.fromInt(sumLen(noise)))
