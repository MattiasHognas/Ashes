// expect: 2990 18893 0
// A record of closures built by a loop whose capture type is kept out of reference-counted data (a
// closure of the same type captures a type variable): the loop keeps the records in the arena and
// copies them whole, so the closures still read their captured lists after the loop
type Pair =
    | first: Int -> Int
    | second: Int -> Int

let recursive words (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else words(n - 1)("w" + Ashes.Text.fromInt(n) :: acc)

let recursive total (xs: List(Str)) (t: Int) =
    match xs with
        | [] -> t
        | x :: rest -> total(rest)(t + Ashes.Text.byteLength(x))

let pair (n: Int) =
    (let ws = words(n)([])
    in
        let s = "s" + Ashes.Text.fromInt(n)
        in
            Pair(first = given (k: Int) -> k + total(ws)(0), second = given (k: Int) -> k + Ashes.Text.byteLength(s)))

let recursive build (n: Int) (acc: List(Pair)) =
    if n == 0
    then acc
    else build(n - 1)(pair(n % 9 + 1) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive apply (ps: List(Pair)) (t: Int) =
    match ps with
        | [] -> t
        | p :: rest -> apply(rest)(t + p.first(1) + p.second(2))

let keepAny x =
    given (xs: List(Str)) ->
        given (k: Int) ->
            match [x] with
                | [] -> k
                | _ -> k + 1

let probeK = keepAny("q")([])(1) + keepAny(2)([])(3)

let ps = build(200)([])

let spent = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(apply(ps)(0)) + " " + Ashes.Text.fromInt(spent) + " " + Ashes.Text.fromInt(probeK - 6))
