// expect: used! a1b2ca1b2d|6|1003c3#3p/1004c3#3p|8e5|4f6#3p5f6#4p|6g7#5p7h8#6p|3l1#2p,4l2#3p,5l3#4p,|13i9#8p/14i9#8p33j1#3p|2000
// The declining helper is used: called once, its result printed before the rest.
// As function_returning_a_local_closure_applied_to_a_further_argument_and_kept_as_a_closure,
// beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let join3 (a: Str) (b: Str) (c: Str) = a + b + c

let sum3 (a: Int) (b: Int) (c: Int) = a + b + c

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

let listed (xs: List(Str)) =
    (let ys = Ashes.Collection.List.append(xs)(["z" + Ashes.Text.fromInt(9)])
    in
        let mk (k: Int) (y: Int) =
            given (x) ->
                match ys with
                    | h :: _ -> Ashes.Text.fromInt(x + k + y) + h
                    | [] -> "none"
        in mk(1))

let both (xs: List(Str)) = (pair(xs)(2), pair(xs)(3))

let chosen (b: Bool) (xs: List(Str)) =
    if b
    then pair(xs)(4)
    else pair(xs)(5)

let twice (f: Int -> Str) (n: Int) = f(n) + "/" + f(n + 1)

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(pair(["l" + Ashes.Text.fromInt(n)])(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) =
    match fs with
        | [] -> ""
        | f :: rest -> f(1) + "," + callAll(rest)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let f1 = join3("a" + Ashes.Text.fromInt(1))("b" + Ashes.Text.fromInt(2))

let f2 = sum3(1)(2)

let f3 = pair(["c" + Ashes.Text.fromInt(3), "q"])(2)

let f4 = listed(["e" + Ashes.Text.fromInt(5)])(6)

let p = both(["f" + Ashes.Text.fromInt(6)])

let c1 = chosen(true)(["g" + Ashes.Text.fromInt(7)])

let c2 = chosen(false)(["h" + Ashes.Text.fromInt(8)])

let fs = collect(3)([])

let count = churn(1000)([])

let fromP =
    match p with
        | (a, b) -> a(1) + b(1)

let direct =
    twice(pair(["i" + Ashes.Text.fromInt(9)])(7))(5) + pair(["j" + Ashes.Text.fromInt(1)])(2)(30)

let more = churn(1000)([])

Ashes.IO.print(f1("c") + f1("d") + "|" + Ashes.Text.fromInt(f2(3)) + "|" + twice(f3)(count) + "|" + f4(1) + "|" + fromP + "|" + c1(1) + c2(1) + "|" + callAll(fs) + "|" + direct + "|" + Ashes.Text.fromInt(count + more))
