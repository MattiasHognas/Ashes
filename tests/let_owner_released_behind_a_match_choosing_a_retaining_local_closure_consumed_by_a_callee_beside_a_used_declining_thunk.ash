// expect: used! 8a19a1/q76q78/empty4empty5|1000
// The declining helper is used: called once, its result printed before the rest.
// As let_owner_released_behind_a_match_choosing_a_retaining_local_closure_consumed_by_a_callee, beside a used declining helper.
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
    (let ys = Ashes.Collection.List.append(xs)(["z"])
    in
        match ys with
            | h :: _ ->
                let mk (k: Int) =
                    given (x) -> Ashes.Text.fromInt(x + k) + h
                in mk(3)
            | [] ->
                given (x) -> Ashes.Text.fromInt(x))

let pick (xs: List(Str)) =
    (let ys =
        Ashes.Collection.List.filter(given (s) -> s != "skip")(xs)
    in
        match ys with
            | h :: _ ->
                let mk (k: Int) =
                    given (x) -> h + Ashes.Text.fromInt(x * k)
                in mk(2)
            | [] ->
                given (x) -> "empty" + Ashes.Text.fromInt(x))

let applyTwice (h: Int -> Str) (n: Int) = h(n) + h(n + 1)

let viaKeep =
    applyTwice(keep(["a" + Ashes.Text.fromInt(1)]))(5)

let viaPick =
    applyTwice(pick(["q" + Ashes.Text.fromInt(7)]))(3)

let viaEmpty =
    applyTwice(pick([]))(4)

let count = churn(1000)([])

Ashes.IO.print(viaKeep + "/" + viaPick + "/" + viaEmpty + "|" + Ashes.Text.fromInt(count))
