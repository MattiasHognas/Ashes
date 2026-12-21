// expect: used! 1001ab7#3o|1002ab7#3o|1033pq5#3p|21cd1#3o|1000
// The declining helper is used: called once, its result printed before the rest.
// As function_returning_a_local_closure_over_its_own_let_string_read_after_further_allocations, beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let keep (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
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
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let g = keep(["ab" + Ashes.Text.fromInt(7), "cd"])

let count = churn(1000)([])

let viaPair = pair(["pq" + Ashes.Text.fromInt(5)])(2)(count + 30)

Ashes.IO.print(g(count) + "|" + g(count + 1) + "|" + viaPair + "|" + keep(["cd" + Ashes.Text.fromInt(1)])(20) + "|" + Ashes.Text.fromInt(count))
