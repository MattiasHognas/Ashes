// expect: 0m05- 0m05= 0m25- 0m55= 0m45- 0m125= 0m65- 0m215= 0m45- 0m135= p1 p2 . p1 p2 p3 . 11858
// A loop that reads no other function answers a text and a closure of its state beside a part it
// leaves open, read as a text here and as a list there. The loop is copied for each of the two types,
// as one that reads another function is, and releases the closures its rounds swap.
let mk (n: Int) =
    (let s = "m" + Ashes.Text.fromInt(n)
    in
        given (x: Int) -> s + Ashes.Text.fromInt(x))

let recursive swapped (n: Int) (a: Int -> Str) (b: Int -> Str) =
    (let t = (Ashes.Text.fromInt(n), b)
    in
        match t with
            | (s, g) ->
                if n <= 0
                then (s, g, None)
                else swapped(n - 1)(b)(a))

let recursive labelled (n: Int) acc =
    if n <= 0
    then (acc, None)
    else labelled(n - 1)("p" + Ashes.Text.fromInt(n) :: acc)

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
        | (s, g, o) -> s + g(5) + show(o)

let line (n: Int) =
    shown(ofText)(n * 2
    |> mk
    |> swapped(n)(mk(n + 1))) + " " + shown(ofList)(n * 6
    |> mk
    |> swapped(n)(mk(n * 4 + 1)))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(line(i % 7)))

let words r =
    match r with
        | (xs, o) ->
            Ashes.Text.join(" ")(xs) + " " + (match o with
                | Some(s) -> s + "!"
                | None -> ".")

let counted r =
    match r with
        | (xs, o) ->
            Ashes.Text.join(" ")(xs) + " " + (match o with
                | Some(ys) -> Ashes.Text.join("+")(ys)
                | None -> ".")

Ashes.IO.print(line(0) + " " + line(1) + " " + line(2) + " " + line(5) + " " + line(3) + " " + words(labelled(2)([])) + " " + counted(labelled(3)([])) + " " + Ashes.Text.fromInt(rounds(1000)(0)))
