// expect: 9 a1d5a7c3c6c9d2a4d8 | 3 b3 b2 b1 b0 | 8 27 | 1000 | 3 t1t2t3/t2t3/t3/3 t1t2t3
// The state of a loop is a tuple of five lists, too wide for its release to be written out at every
// place. The lists change places every round and take one more text each; a tuple of lists of lists
// and of pairs, one a closure captures and calls after the loop, and many rounds.
let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + join(rest)

let recursive count (xs: List(Str)) =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let name (letter: Str) (i: Int) = letter + Ashes.Text.fromInt(i)

let recursive turning (i: Int) (s: (List(Str), List(Str), List(Str), List(Str), List(Str))) =
    if i <= 0
    then s
    else
        match s with
            | (a, b, c, d, e) ->
                if i % 3 == 0
                then turning(i - 1)((a, b, name("c")(i) :: c, d, e))
                else
                    if i % 3 == 1
                    then turning(i - 1)((name("a")(i) :: a, b, c, d, e))
                    else turning(i - 1)((d, b, c, name("d")(i) :: a, e))

let empty = ([], [], [], [], [])

let all (s: (List(Str), List(Str), List(Str), List(Str), List(Str))) =
    match s with
        | (a, b, c, d, e) -> Ashes.Text.fromInt(count(a) + count(b) + count(c) + count(d) + count(e)) + " " + join(a) + join(b) + join(c) + join(d) + join(e)

let sorted (n: Int) =
    (let recursive go (i: Int) (s: (List(Str), List(Str), List(Str), List(Str), List(Str))) =
        if i < 0
        then s
        else
            match s with
                | (a, b, c, d, e) -> go(i - 1)((b, c, d, name("b")(i) :: e, a))
    in
        match go(n)(empty) with
            | (a, b, c, d, e) -> Ashes.Text.fromInt(count(a) + count(b) + count(c) + count(d) - count(e)) + " " + join(a) + " " + join(b) + " " + join(c) + " " + join(d))

let held (i: Int) =
    (let s = turning(i)(empty)
    in
        given (k: Int) ->
            match s with
                | (a, b, c, d, e) -> count(a) + count(b) + count(c) + count(d) + count(e) + k)

let recursive nested (i: Int) (s: (List(List(Str)), List((Str, Str)), List(Str))) =
    if i <= 0
    then s
    else
        match s with
            | (lists, pairs, texts) -> nested(i - 1)(((name("t")(i) :: texts) :: lists, (name("t")(i), "x") :: pairs, name("t")(i) :: texts))

let recursive joined (xs: List(List(Str))) =
    match xs with
        | [] -> ""
        | x :: rest -> join(x) + "/" + joined(rest)

let recursive added (n: Int) (sum: Int) =
    if n <= 0
    then sum
    else added(n - 1)(sum + held(n % 4)(1))

let shown =
    match nested(3)(([], [], [])) with
        | (lists, pairs, texts) ->
            Ashes.Text.fromInt(Ashes.Collection.List.length(lists)) + " " + joined(lists) + Ashes.Text.fromInt(Ashes.Collection.List.length(pairs)) + " " + join(texts)

let adder = held(7)

Ashes.IO.print(all(turning(9)(empty)) + " | " + sorted(4) + " | " + Ashes.Text.fromInt(adder(1)) + " " + Ashes.Text.fromInt(adder(20)) + " | " + Ashes.Text.fromInt(added(400)(0)) + " | " + shown)
