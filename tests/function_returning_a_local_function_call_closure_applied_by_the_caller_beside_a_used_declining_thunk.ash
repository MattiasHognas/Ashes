// expect: used! 21ab73o|33pq5|2gh93o|3gh93o|1000
// The declining helper is used: called once, its result printed before the rest.
// As function_returning_a_local_function_call_closure_applied_by_the_caller, beside a used
// declining helper.
let keep (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let mk (k: Int) =
            let own = Ashes.Text.fromInt(k * 3) + "o"
            in
                given (x) -> Ashes.Text.fromInt(x + k) + tag + own
        in mk(1))

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            given (x) -> Ashes.Text.fromInt(x + k + y) + tag
        in mk(1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let show (n: Int) = keep(["ab" + Ashes.Text.fromInt(n), "cd"])(20)

let first = show(7)

let second = pair(["pq" + Ashes.Text.fromInt(5), "cd"])(2)(30)

let g = keep(["gh" + Ashes.Text.fromInt(9)])

let third = g(1) + "|" + g(2)

let count = churn(1000)([])

Ashes.IO.print(first + "|" + second + "|" + third + "|" + Ashes.Text.fromInt(count))
