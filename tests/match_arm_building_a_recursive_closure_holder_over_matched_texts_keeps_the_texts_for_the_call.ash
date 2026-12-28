// expect: chain=17 branch=17 rounds 0=0 1=8 2=17 1000=511286 after=6000
type Chain =
    | End
    | Link(Int -> Int, Str, Chain)

let texts (n: Int) = (Ashes.Text.fromInt(n) + "q", Ashes.Text.fromInt(n) + "ab")

let recursive fill (n: Int) (acc: List((Str, Str))) =
    if n <= 0
    then acc
    else fill(n - 1)(texts(n + 100000) :: acc)

let recursive digits (xs: List((Str, Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | (_, s) :: rest -> digits(rest)(acc + Ashes.Text.byteLength(s) - 2)

let recursive total c =
    match c with
        | End -> 0
        | Link(f, s, rest) -> f(1) + Ashes.Text.byteLength(s) + total(rest)

let use c =
    (let other =
        digits(fill(3)([]))(0)
    in total(c) + other - 18)

let chained (i: Int) =
    use(match texts(3) with
        | (a, s) ->
            End
            |> Link(given (x: Int) -> x)(a)
            |> Link(given (x: Int) -> x + i)(s))

let branch (i: Int) =
    use(match texts(3) with
        | (a, s) ->
            if i > 1
            then
                End
                |> Link(given (x: Int) -> x)(a)
                |> Link(given (x: Int) -> x + i)(s)
            else
                End
                |> Link(given (x: Int) -> x)(s)
                |> Link(given (x: Int) -> x + i)(a))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + use(match texts(i) with
            | (a, s) ->
                End
                |> Link(given (x: Int) -> x)(a)
                |> Link(given (x: Int) -> x + i)(s)))

let show (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print("chain=" + show(chained(1) + chained(2)) + " branch=" + show(branch(1) + branch(2)) + " rounds 0=" + show(rounds(0)(0)) + " 1=" + show(rounds(1)(0)) + " 2=" + show(rounds(2)(0)) + " 1000=" + show(rounds(1000)(0)) + " after=" + show(digits(fill(1000)([]))(0)))
