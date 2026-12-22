// expect: 1001ab7#3o:5|1033pq5#3p1034pq5#4p|1000
// A function returns a call of its local function, a closure over the enclosing let owner and
// its own let string; the closure is stored in a tuple another function returns, and a two-stage
// partial application of a second one in a returned list, both applied after 1,000 allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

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

let wrap (xs: List(Str)) = (keep(xs), 5)

let stages (xs: List(Str)) = [pair(xs)(2), pair(xs)(3)]

let applyAll (hs: List(Int -> Str)) (n: Int) =
    match hs with
        | [] -> ""
        | h :: rest ->
            match rest with
                | [] -> h(n)
                | h2 :: _ -> h(n) + h2(n)

let wrapped = wrap(["ab" + Ashes.Text.fromInt(7), "cd"])

let listed = stages(["pq" + Ashes.Text.fromInt(5)])

let count = churn(1000)([])

let fromWrapped =
    match wrapped with
        | (h, n) -> h(count) + ":" + Ashes.Text.fromInt(n)

Ashes.IO.print(fromWrapped + "|" + applyAll(listed)(count + 30) + "|" + Ashes.Text.fromInt(count))
