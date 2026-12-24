// expect: k01k02-|k01k02= k01k102-|k01k302= k01k402-|k01k802= 16500 1000
// A loop matches the pair a round makes of a new closure and a parameter, and answers its parts beside
// a part it leaves open, which is read as a text here and as a list there. The function is copied for
// each of the two types from one tree, and the round of a copy gives the pair's reference back once.
let recursive made (i: Int) acc =
    if i <= 0
    then acc
    else made(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let s = "k" + Ashes.Text.fromInt(n)
    in
        given (x: Int) -> s + Ashes.Text.fromInt(x))

let recursive called (n: Int) (a: Int -> Str) (b: Int -> Str) =
    (let t =
        let c = mk(n)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g, None)
                else called(n - 1)(b)(a))

let ofText o =
    match o with
        | Some(s) -> s + ""
        | None -> "-"

let ofList o =
    match o with
        | Some(xs) -> Ashes.Text.join(",")(xs)
        | None -> "="

let shown show r =
    match r with
        | (f, g, o) -> f(1) + g(2) + show(o)

let line (n: Int) =
    shown(ofText)(20 * n
    |> mk
    |> called(n)(mk(10 * n))) + "|" + shown(ofList)(40 * n
    |> mk
    |> called(n)(mk(30 * n)))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(line(i % 4)))

let xs = made(1000)([])

Ashes.IO.print(line(0) + " " + line(1) + " " + line(2) + " " + Ashes.Text.fromInt(rounds(1000)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(xs)))
