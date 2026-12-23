// expect: 6 8 | 8 12 | 7 | 4 28 | 1100 | 9 9 | 700000 1000
// A local function of an open type returns a closure literal in one branch and, in the other, a
// closure over another closure it bound. The first stays in the arena, the second is built on the
// counted heap and returned as it is: a caller that asked for it got no answer, copied it and left
// the original with everything it held. In `plain` the closure captured has no captures of its own
// left: its counted copy got an empty environment nothing frees. Closures called where they are
// made, returned, called twice, kept in a list and called after further allocations, and 100000
// rounds.
let make (n: Int) = Ashes.Text.fromInt(n) + "q"

let size (s: Str) = Ashes.Text.byteLength(s)

let build (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let levels (n: Int) =
            if n == 0
            then
                given (x) -> (x + x, base)
            else
                let below =
                    given (x) -> (x + x, base)
                in
                    given (x) ->
                        match below(x) with
                            | (a, s) -> (a + x, s + base)
        in
            let f = levels(depth)
            in
                given (x: Int) -> f(x))

let plain (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let levels (n: Int) =
            if n == 0
            then
                given (x) -> (x + x, base)
            else
                let below =
                    given (x) -> x
                in
                    given (x) -> (below(x) + x + x, base)
        in
            let f = levels(depth)
            in
                given (x: Int) -> f(x))

let text (i: Int) =
    (let base = make(i)
    in
        let levels (n: Int) =
            if n == 0
            then
                given (x) -> x + x
            else
                let twice =
                    given (x) -> x + x
                in
                    given (x) -> twice(x) + x
        in
            let f = levels(1)
            in
                f("a") + base + Ashes.Text.fromInt(size(f("bb")) + 4))

let sum p =
    match p with
        | (a, s) -> a + size(s)

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else collect(n - 1)(build(n % 9)(n % 2) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + sum(f(1)))

let recursive churn (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else churn(n - 1)(n :: acc)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + sum(build(1)(1)(1)) + sum(plain(1)(1)(1)) - 5)

let kept = build(3)(1)

let first =
    1
    |> kept
    |> sum

let list = collect(200)([])

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(2
|> build(1)(0)
|> sum) + " " + show(sum(build(1)(1)(1)) + 1) + " | " + show(2
|> plain(1)(1)
|> sum) + " " + show(3
|> plain(12)(1)
|> sum) + " | " + show(first) + " | " + show(1
|> build(5)(0)
|> sum) + " " + show(size(text(2)) * 4) + " | " + show(total(list)(0)) + " | " + show(first + 2) + " " + show(sum(kept(1)) + 2) + " | " + show(rounds(100000)(0)) + " " + show(later))
