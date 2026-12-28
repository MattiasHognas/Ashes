// expect: 804 731 974 1194 753 1026 1011 863
// The same loops run in the handled body after the operation, while the post of the arm is pending,
// and in the post itself. The operation carries a closure the post calls after the loop replaced it
// in its parameter: the post holds a reference of its own.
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
    | ask : (Int -> Int) -> Int

capability Tell =
    | tell : Int -> Int

let under (k: Int) =
    handle let g0 = mk(k % 5)
    in
        let a = Ask.ask(g0)
        in
            let f = br(k)(g0)
            in
                let h = chained(k % 30)(g0)
                in f(a) + h(a) + noise(200) with
        | Ask.ask(g) ->
            let r = resume(g(1) % 5)
            in (r + g(2) + noise(500) + one(r % 7)) % 100000

let outer (k: Int) =
    handle let b = Tell.tell(k)
    in under(b) + one(k) with
        | Tell.tell(v) ->
            let r = resume(v + 1)
            in r + one(v)

Ashes.IO.print(Ashes.Text.fromInt(under(0)) + " " + Ashes.Text.fromInt(under(1)) + " " + Ashes.Text.fromInt(under(2)) + " " + Ashes.Text.fromInt(under(100000)) + " " + Ashes.Text.fromInt(outer(0)) + " " + Ashes.Text.fromInt(outer(1)) + " " + Ashes.Text.fromInt(outer(2)) + " " + Ashes.Text.fromInt(outer(1000)))
