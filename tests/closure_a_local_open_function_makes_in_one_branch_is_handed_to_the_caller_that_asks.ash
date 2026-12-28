// expect: 10 14 | 13 | 9 | 26 | 8 16 | 800000 1000
// A local function of an open type returns a closure literal in one branch and, in the other, a
// closure over another closure it bound. The first stays in the arena, the second is built on the
// counted heap, and the function returned it as it is: a caller that asked for the closure got no
// answer, copied it and left the original with everything it held, its dictionary among it.
// The closure called where it is made, returned, called twice, beside a third branch, over two
// owned strings, and called after further allocations, and 100000 rounds.
let make (n: Int) = Ashes.Text.fromInt(n) + "q"

let size (s: Str) = Ashes.Text.byteLength(s)

let build (i: Int) =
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
            let f = levels(3)
            in
                given (x: Int) -> f(x))

let branches (i: Int) =
    (let base = make(i)
    in
        let levels (n: Int) =
            if n == 0
            then
                given (x) -> (x + x, base)
            else
                let below =
                    given (x) -> (x, base)
                in
                    if n == 1
                    then
                        given (x) ->
                            match below(x) with
                                | (a, s) -> (a + x + x, s)
                    else
                        given (x) ->
                            match below(x) with
                                | (a, s) -> (a + x, s + s)
        in
            let f = levels(1)
            in
                given (x: Int) -> f(x))

let two (i: Int) =
    (let base = make(i)
    in
        let other = make(i + 1)
        in
            let levels (n: Int) =
                if n == 0
                then
                    given (x) -> (x + x, base + other)
                else
                    let below =
                        given (x) -> (x + x, other)
                    in
                        given (x) ->
                            match below(x) with
                                | (a, s) -> (a + x, s + base)
            in
                let f = levels(2)
                in
                    given (x: Int) -> f(x))

let sum p =
    match p with
        | (a, s) -> a + size(s)

let recursive churn (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else churn(n - 1)(n :: acc)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + sum(build(1)(1)) + sum(two(1)(2)) + sum(branches(2)(1)) - 14)

let kept = build(3)

let first =
    1
    |> kept
    |> sum

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(2
|> build(1)
|> sum) + " " + show(sum(build(12)(2)) + 2) + " | " + show(3
|> two(3)
|> sum) + " | " + show(sum(branches(3)(2)) + 1) + " | " + show(7
|> two(9)
|> sum) + " | " + show(first + 1) + " " + show(first + sum(kept(1)) + 2) + " | " + show(rounds(100000)(0)) + " " + show(later))
