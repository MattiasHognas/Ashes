// expect: 1003a1|1004a1|q72000|empty1000|1000
// A let owner whose value is a match choosing between a call of a local function returning a
// closure over a pattern binder of the owner and a closure capturing nothing; the closures are
// applied after 1,000 further allocations, from both arms.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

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

let f = keep(["a" + Ashes.Text.fromInt(1)])

let g = pick(["skip", "q" + Ashes.Text.fromInt(7)])

let e = pick(["skip"])

let count = churn(1000)([])

Ashes.IO.print(f(count) + "|" + f(count + 1) + "|" + g(count) + "|" + e(count) + "|" + Ashes.Text.fromInt(count))
