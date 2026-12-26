// expect: 6 14 22 806;16 24 32 40;6 7 8 9;6 13 13 22;181000;806 24;40006;1000
// A loop pairs its closure with a new one in a helper and goes on with a closure over the pair, so the
// closure it returns reads every one before it. The chain alone, with a second parameter handed on in
// turn, with an exit that may return a closure that is no link, and one going on with the closure it
// was given every other round. 0 to 3, 100 and 5,000 rounds, 1,000 chains called once, and two chains
// called again after 1,000 further allocations.
let recursive build (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let both p x =
    match p with
        | (f, g) -> f(x) + g(x)

let pair f g = (f, g)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive chain (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let p =
            2
            |> mk
            |> same
            |> pair(f)
        in
            chain(i - 1)(given (x: Int) -> both(p)(x) + 1)

let recursive turned (i: Int) (f: Int -> Int) (g: Int -> Int) =
    if i <= 0
    then
        given (x: Int) -> f(x) + g(x)
    else
        let p =
            2
            |> mk
            |> same
            |> pair(f)
        in
            turned(i - 1)(g)(given (x: Int) -> both(p)(x) + 1)

let recursive chosen (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        if i == 100
        then
            given (x: Int) -> x + i
        else
            let p =
                1
                |> mk
                |> same
                |> pair(f)
            in
                chosen(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive other (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let p =
            i
            |> mk
            |> same
            |> pair(f)
        in
            if i % 2 == 0
            then other(i - 1)(f)
            else
                other(i - 1)(given (x: Int) -> both(p)(x) + 1)

let row (f: Int -> Int) =
    num(f(0)) + " " + num(f(1)) + " " + num(f(2)) + " " + num(f(3))

let ofChain (n: Int) =
    chain(n)(mk(1))(5)

let ofTurned (n: Int) =
    turned(n)(mk(1))(mk(5))(5)

let ofChosen (n: Int) =
    chosen(n)(mk(1))(5)

let ofOther (n: Int) =
    other(n)(mk(1))(5)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else repeat(n - 1)(acc + ofChain(2) + ofTurned(2) + ofChosen(100) + ofOther(3))

let kept =
    1
    |> mk
    |> chain(100)

let keptTurned =
    5
    |> mk
    |> turned(1)(mk(1))

let first =
    num(ofChain(0)) + " " + num(ofChain(1)) + " " + num(ofChain(2)) + " " + num(kept(5))

let total = repeat(1000)(0)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(first + ";" + row(ofTurned) + ";" + row(ofChosen) + ";" + row(ofOther) + ";" + num(total) + ";" + num(kept(5)) + " " + num(keptTurned(5)) + ";" + num(ofChain(5000)) + ";" + num(noise))
