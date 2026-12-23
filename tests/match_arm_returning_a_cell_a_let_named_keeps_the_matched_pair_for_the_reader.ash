// expect: let=12 twice=12 branches=12 nested=12 returned=12 loop end=12 named=16 rounds 0=0 1=6 2=12 1000=9786 100000=1377790 handed on 0=4 1=6 1000=12 list 0=0 1=6 1000=9786 after=6000
type Held =
    | Held(Int -> Int, Str)

type Named =
    | Named(Str, Int)

let grow (s: Str) =
    given (x: Int) -> x + Ashes.Text.byteLength(s)

let make (n: Int) = (grow(Ashes.Text.fromInt(n) + "q"), Ashes.Text.fromInt(n) + "ab")

let numbered (n: Int) = (Ashes.Text.fromInt(n) + "tail", n)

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

let useNamed h =
    (let other =
        digits(fill(3)([]))(0)
    in
        match h with
            | Named(s, k) -> k + Ashes.Text.byteLength(s) + other - 18)

let once (i: Int) =
    use(match make(3) with
        | (f, s) ->
            let h = Held(f)(s)
            in h)

let twice (i: Int) =
    use(match make(3) with
        | (f, s) ->
            let h = Held(f)(s)
            in
                let k = h
                in k)

let branches (i: Int) =
    use(match make(3) with
        | (f, s) ->
            if i > 1
            then
                let h = Held(f)(s)
                in h
            else
                let k = Held(f)("abc")
                in k)

let nested (i: Int) =
    use(match make(3) with
        | (f, s) ->
            match make(4) with
                | (g, t) ->
                    let h = Held(f)(t)
                    in h)

let returned (i: Int) =
    match make(i) with
        | (f, s) ->
            let h = Held(f)(s)
            in h

let recursive loopEnd (i: Int) =
    if i <= 0
    then
        match make(3) with
            | (f, s) ->
                let h = Held(f)(s)
                in h
    else loopEnd(i - 1)

let named (i: Int) =
    useNamed(match numbered(3) with
        | (s, k) ->
            let n = Named(s)(k)
            in n)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + use(match make(i) with
            | (f, s) ->
                let h = Held(f)(s)
                in h))

let recursive handedOn (i: Int) (h: Held) =
    if i <= 0
    then use(h)
    else
        handedOn(i - 1)(match make(i) with
            | (f, s) ->
                let k = Held(f)(s)
                in k)

let recursive gather (i: Int) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        gather(i - 1)((match make(i) with
            | (f, s) ->
                let h = Held(f)(s)
                in h) :: acc)

let recursive sum (xs: List(Held)) (acc: Int) =
    match xs with
        | [] -> acc
        | h :: rest -> sum(rest)(acc + use(h))

let show (n: Int) = Ashes.Text.fromInt(n)

let forms (u: Int) =
    "let=" + show(once(1) + once(2)) + " twice=" + show(twice(1) + twice(2)) + " branches=" + show(branches(1) + branches(2)) + " nested=" + show(nested(1) + nested(2)) + " returned=" + show(use(returned(3)) + use(returned(4))) + " loop end=" + show(use(loopEnd(0)) + use(loopEnd(5))) + " named=" + show(named(1) + named(2))

let looped (u: Int) =
    " rounds 0=" + show(rounds(0)(0)) + " 1=" + show(rounds(1)(0)) + " 2=" + show(rounds(2)(0)) + " 1000=" + show(rounds(1000)(0)) + " 100000=" + show(rounds(100000)(0))

let start (u: Int) =
    Held(grow("z"))("zz")

let handed (u: Int) =
    " handed on 0=" + show(0
    |> start
    |> handedOn(0)) + " 1=" + show(0
    |> start
    |> handedOn(1)) + " 1000=" + show(handedOn(1000)(start(0)) + handedOn(2)(start(0)))

let listed (u: Int) =
    " list 0=" + show(sum(gather(0)([]))(0)) + " 1=" + show(sum(gather(1)([]))(0)) + " 1000=" + show(sum(gather(1000)([]))(0))

Ashes.IO.print(forms(0) + looped(0) + handed(0) + listed(0) + " after=" + show(digits(fill(1000)([]))(0)))
