// expect: used! a1?3|a1?9/a1?10|b2?5b2?+1b2?b2?~|b2?11b2?+1b2?b2?~/b2?12b2?+1b2?b2?~|e5?12f6?23f6?+1f6?f6?~|2000
// The declining helper is used: called once, its result printed before the rest.
// As let_owner_read_through_a_second_local_closure_released_behind_the_copied_closure_result,
// beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let viaOne (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "?"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) =
                given (x) ->
                    x + k
                    |> Ashes.Text.fromInt
                    |> h
            in mk(2))

let viaTwo (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "?"
            | [] -> "none"
    in
        let other =
            tag + "+" + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))
        in
            let h =
                given (y) -> tag + y
            in
                let g =
                    given (y) -> h(y) + other + tag
                in
                    let mk (k: Int) =
                        given (x) ->
                            g(Ashes.Text.fromInt(x + k)) + h("~")
                    in mk(3))

let twice (f: Int -> Str) (n: Int) = f(n) + "/" + f(n + 1)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let a = viaOne(["a" + Ashes.Text.fromInt(1), "q"])

let b = viaTwo(["b" + Ashes.Text.fromInt(2)])

let count = churn(1000)([])

let direct = viaOne(["e" + Ashes.Text.fromInt(5)])(10) + viaTwo(["f" + Ashes.Text.fromInt(6)])(20)

let more = churn(1000)([])

Ashes.IO.print(a(1) + "|" + twice(a)(7) + "|" + b(2) + "|" + twice(b)(8) + "|" + direct + "|" + Ashes.Text.fromInt(count + more))
