// expect: used! 1001a1#a1#|1001b2#9b2#|1003c3#4c3#|13d4#|2000
// The declining helper is used: called once, its result printed before the rest.
// As local_partial_application_stored_in_a_tuple_beside_its_let_owner_and_a_second_closure,
// beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let withTag (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(1)
            in (f, tag))

let twoClosures (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(1)
            in
                let g = pairUp(2)
                in (f, 7, g))

let sameTwice (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(3)
            in (f, f))

let direct (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in (pairUp(4), 9))

let show (f: Int -> (Int, Str)) (n: Int) =
    match f(n) with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let a = withTag(["a" + Ashes.Text.fromInt(1), "q"])

let b = twoClosures(["b" + Ashes.Text.fromInt(2)])

let c = sameTwice(["c" + Ashes.Text.fromInt(3)])

let d = direct(["d" + Ashes.Text.fromInt(4)])

let count = churn(1000)([])

let fromA =
    match a with
        | (f, t) -> show(f)(count) + t

let fromB =
    match b with
        | (f, k, g) -> show(f)(count) + show(g)(k)

let fromC =
    match c with
        | (f, g) -> show(f)(count) + show(g)(1)

let fromD =
    match d with
        | (f, k) -> show(f)(k)

let more = churn(1000)([])

Ashes.IO.print(fromA + "|" + fromB + "|" + fromC + "|" + fromD + "|" + Ashes.Text.fromInt(count + more))
