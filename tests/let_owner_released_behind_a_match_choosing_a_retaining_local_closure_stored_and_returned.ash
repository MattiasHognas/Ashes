// expect: 1003a1:5|q72000empty1000|1000
// A let owner whose value is a match choosing between a call of a local function returning a
// closure over a pattern binder of the owner and a closure capturing nothing; the closures are
// stored in a tuple and a list other functions return, then applied after 1,000 allocations.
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

let wrap (xs: List(Str)) = (keep(xs), 5)

let both (xs: List(Str)) = [pick(xs), pick([])]

let applyAll (hs: List(Int -> Str)) (n: Int) =
    match hs with
        | [] -> ""
        | h :: rest ->
            match rest with
                | [] -> h(n)
                | h2 :: _ -> h(n) + h2(n)

let wrapped = wrap(["a" + Ashes.Text.fromInt(1)])

let listed = both(["q" + Ashes.Text.fromInt(7)])

let count = churn(1000)([])

let fromWrapped =
    match wrapped with
        | (h, n) -> h(count) + ":" + Ashes.Text.fromInt(n)

Ashes.IO.print(fromWrapped + "|" + applyAll(listed)(count) + "|" + Ashes.Text.fromInt(count))
