// expect: 11 26 48 17
// A loop replaces its closure parameter each iteration (`br(i - 1)(given (x) -> next(x) + i)`) in a
// program that declares a capability and handles nothing: the old closure is released at the back
// edge as in a program without one.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + total(xs)(0))

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let noise (k: Int) =
    []
    |> texts(k)
    |> Ashes.Collection.List.length

let recursive br (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next = mk(3)
        in
            if i % 3 == 0
            then br(i - 1)(next)
            else
                br(i - 1)(given (x: Int) -> next(x) % 1000 + i)

let recursive chained (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let g =
            given (x: Int) -> f(x) % 1000 + i
        in
            chained(i - 1)(given (x: Int) -> g(x) * 2 % 1000)

let one (n: Int) =
    (let a =
        1
        |> mk
        |> br(n)
    in
        let b =
            2
            |> mk
            |> chained(n % 50)
        in a(3) + b(4))

capability Ask =
    | ask : Int -> Int

Ashes.IO.print(Ashes.Text.fromInt(one(0)) + " " + Ashes.Text.fromInt(one(1)) + " " + Ashes.Text.fromInt(one(2)) + " " + Ashes.Text.fromInt(one(100000)))
