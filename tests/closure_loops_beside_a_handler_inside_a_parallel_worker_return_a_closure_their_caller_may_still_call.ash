// expect: 1.2.3.lit0Q,lit0R,4,6,9,lit0e,792/lit1Q,0,10,5,20,1-0.1,792/lit2Q,0,10,5,46,2-1.2,792/lit3Q,0,10,5,106,3-2.3,792/lit5Q,0,10,5,546,5-4.5,792
// Loops that hand a closure on, rebuild it, or return the one the caller built when no iteration runs,
// in a program one of whose parallel workers installs a handler that works on after resuming.
// Outside the general contract: the loops' closures are not all released.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + total(xs)(0))

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let recursive entry (i: Int) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        entry(i - 1)(given (u: Unit) -> Ashes.Text.fromInt(i - 1))

let recursive branching (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next = mk(3)
        in
            if i % 3 == 0
            then branching(i - 1)(next)
            else
                if i % 3 == 1
                then
                    branching(i - 1)(given (x: Int) -> next(x) + i)
                else branching(i - 1)(f)

let recursive skipping (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next = mk(i % 4)
        in
            if i % 2 == 0
            then skipping(i - 1)(f)
            else
                skipping(i - 1)(given (x: Int) -> next(x) + i)

let recursive chained (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let g =
            given (x: Int) -> f(x) + i
        in
            chained(i - 1)(given (x: Int) -> g(x) * 2 % 1000)

let recursive walking (i: Int) (xs: List(Str)) (f: Unit -> Str) =
    match xs with
        | [] -> f
        | x :: rest ->
            let t = x + "-" + Ashes.Text.fromInt(i)
            in
                let h =
                    given (u: Unit) -> t + "."
                in
                    walking(i + 1)(rest)(given (u: Unit) -> h(u) + x)

let run (n: Int) =
    (let lit = "lit" + Ashes.Text.fromInt(n)
    in
        let none =
            entry(0)(given (u: Unit) -> lit + "Q")
        in
            let some =
                entry(n)(given (u: Unit) -> lit + "R")
            in
                let a =
                    1
                    |> mk
                    |> branching(n)
                in
                    let b =
                        2
                        |> mk
                        |> skipping(n)
                    in
                        let c =
                            3
                            |> mk
                            |> chained(n)
                        in
                            let d =
                                walking(0)(texts(n)([]))(given (u: Unit) -> lit + "e")
                            in
                                let z = noise(300)
                                in
                                    none(Unit) + "," + some(Unit) + "," + Ashes.Text.fromInt(a(3)) + "," + Ashes.Text.fromInt(b(3)) + "," + Ashes.Text.fromInt(c(3)) + "," + d(Unit) + "," + Ashes.Text.fromInt(z))

capability Ask =
    | ask : Int -> Int

let under (k: Int) =
    handle let a = Ask.ask(k)
    in Ashes.Text.fromInt(a) with
        | Ask.ask(u) ->
            let r = resume(u)
            in r + "."

let ys = Ashes.Task.Parallel.map(under)([1, 2, 3])

Ashes.IO.print(joinAll("")(ys) + run(0) + "/" + run(1) + "/" + run(2) + "/" + run(3) + "/" + run(5))
