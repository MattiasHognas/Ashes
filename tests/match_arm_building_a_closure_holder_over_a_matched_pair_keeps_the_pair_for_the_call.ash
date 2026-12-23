// expect: held=12 branch=12 nested=12 named=24 pair=14 rounds 0=0 1=6 2=12 1000=9786 100000=1377790 named 0=0 1=12 2=24 1000=19572 after=6000
type Held =
    | Held(Int -> Int, Str)

let grow (s: Str) =
    given (x: Int) -> x + Ashes.Text.byteLength(s)

let make (n: Int) = (grow(Ashes.Text.fromInt(n) + "q"), Ashes.Text.fromInt(n) + "ab")

let recursive fill (n: Int) (acc: List((Int -> Int, Str))) =
    if n <= 0
    then acc
    else fill(n - 1)(make(n + 100000) :: acc)

let recursive digits (xs: List((Int -> Int, Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | (_, s) :: rest -> digits(rest)(acc + Ashes.Text.byteLength(s) - 2)

let use h =
    (let other =
        digits(fill(3)([]))(0)
    in
        match h with
            | Held(f, s) -> f(1) + Ashes.Text.byteLength(s) + other - 18)

let held (i: Int) =
    use(match make(3) with
        | (f, s) -> Held(f)(s))

let branch (i: Int) =
    use(match make(3) with
        | (f, s) ->
            if i > 1
            then Held(f)(s)
            else Held(f)("abc"))

let nested (i: Int) =
    use(match make(3) with
        | (f, s) ->
            match make(4) with
                | (g, t) ->
                    if i > 1
                    then Held(f)(t)
                    else Held(g)(s))

let named (i: Int) =
    (let h =
        match make(3) with
            | (f, s) -> Held(f)(s)
    in use(h) + use(h))

let both p =
    match p with
        | (h, k) -> use(h) + k

let paired (i: Int) =
    both(match make(3) with
        | (f, s) -> (Held(f)(s), 1))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + use(match make(i) with
            | (f, s) -> Held(f)(s)))

let recursive namedRounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let h =
            match make(i) with
                | (f, s) -> Held(f)(s)
        in namedRounds(i - 1)(acc + use(h) + use(h))

let show (n: Int) = Ashes.Text.fromInt(n)

let forms (u: Int) = "held=" + show(held(1) + held(2)) + " branch=" + show(branch(1) + branch(2)) + " nested=" + show(nested(1) + nested(2)) + " named=" + show(named(1) + named(2)) + " pair=" + show(paired(1) + paired(2))

let looped (u: Int) =
    "rounds 0=" + show(rounds(0)(0)) + " 1=" + show(rounds(1)(0)) + " 2=" + show(rounds(2)(0)) + " 1000=" + show(rounds(1000)(0)) + " 100000=" + show(rounds(100000)(0))

let loopedNames (u: Int) =
    "named 0=" + show(namedRounds(0)(0)) + " 1=" + show(namedRounds(1)(0)) + " 2=" + show(namedRounds(2)(0)) + " 1000=" + show(namedRounds(1000)(0)) + " after=" + show(digits(fill(1000)([]))(0))

Ashes.IO.print(forms(0) + " " + looped(0) + " " + loopedNames(0))
