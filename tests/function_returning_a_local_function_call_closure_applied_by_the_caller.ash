// expect: 21ab73o|33pq5|2gh93o|3gh93o|1000
// A top-level function returns a call of its local function, a closure over the enclosing let
// and an own string; a caller applies it in the same curried call (the stage is released), over
// two stages, and once bound and applied twice; results read after 1,000 further allocations.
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
