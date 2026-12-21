// expect: used! 40ab7#10ab7#21ab7#24ab7#|40x1#10x1#21x1#24x1#|1000
// The declining helper is used: called once, its result printed before the rest.
// As curried_call_through_a_let_alias_of_a_local_function_releases_its_stages, beside a used
// declining helper.
let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let g = pairUp
            in
                let stage (a: Int) (b: Int) = Ashes.Text.fromInt(a * b) + tag
                in
                    let s = stage
                    in
                        let h = s(3)
                        in
                            match g(20) with
                                | (v, t) -> Ashes.Text.fromInt(v) + t + s(2)(5) + h(7) + h(8))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let count = churn(1000)([])

Ashes.IO.print(first + "|" + run(["x" + Ashes.Text.fromInt(1)]) + "|" + Ashes.Text.fromInt(count))
