// expect: used! 1021ab7#|1021x1#|1000
// The declining helper is used: called once, its result printed before the rest.
// As local_partial_application_bound_to_a_let_read_after_further_allocations, beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(1)
            in
                let spent = churn(1000)([])
                in
                    match f(20 + spent) with
                        | (v, t) -> Ashes.Text.fromInt(v) + t)

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let count = churn(1000)([])

Ashes.IO.print(first + "|" + run(["x" + Ashes.Text.fromInt(1)]) + "|" + Ashes.Text.fromInt(count))
