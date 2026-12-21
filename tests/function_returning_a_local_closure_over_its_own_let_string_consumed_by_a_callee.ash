// expect: 4ab7#3o5ab7#3o/1001ab7#3o|36pq5#3p37pq5#3p/1033pq5#3p|1000
// A function returns a call of its local function, a closure over the enclosing let owner and
// its own let string; the closure and a two-stage partial application of a second one are each
// handed to a callee that applies them twice, then applied again after 1,000 allocations.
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

let applyTwice (h: Int -> Str) (n: Int) = h(n) + h(n + 1)

let g = keep(["ab" + Ashes.Text.fromInt(7), "cd"])

let s = pair(["pq" + Ashes.Text.fromInt(5)])(2)

let viaG = applyTwice(g)(3)

let viaS = applyTwice(s)(33)

let count = churn(1000)([])

Ashes.IO.print(viaG + "/" + g(count) + "|" + viaS + "/" + s(count + 30) + "|" + Ashes.Text.fromInt(count))
