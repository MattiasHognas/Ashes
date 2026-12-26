// expect: used! 5x 7x8x 1234 |0x|1x0x|3890 2893
// A curry stage of a generic function (`k2 a b = a`, its parameter quantified) is handed a fresh
// argument only as its persistent copy, so the stage closure keeps the copy and the source is
// released after the call, from a function, a local closure in a loop, or a two-stage partial
// application. The stages are applied after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let k2 a b = a

let k3 a b c = a + b

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let fresh (n: Int) = Ashes.Text.fromInt(n) + "x"

let mk (n: Int) =
    n
    |> fresh
    |> k2

let mk3 (n: Int) =
    n + 1
    |> fresh
    |> k3(fresh(n))

let mkList (n: Int) =
    []
    |> build(n)
    |> k2

let recursive stages i n acc =
    if i >= n
    then acc
    else
        let local =
            given (j: Int) ->
                j
                |> fresh
                |> k2
        in stages(i + 1)(n)(local(i) :: acc)

let recursive runAll (x: Str) fs =
    match fs with
        | [] -> ""
        | f :: rest -> f(x) + runAll(x)(rest)

let recursive countLen fs acc =
    match fs with
        | [] -> acc
        | f :: rest ->
            countLen(rest)(acc + Ashes.Text.length(f("q")))

let s = mk(5)

let s3 = mk3(7)

let sl = mkList(4)

let s0 = stages(0)(0)([])

let s1 = stages(0)(1)([])

let s2 = stages(0)(2)([])

let sBig = stages(0)(1000)([])

let noise =
    []
    |> build(1000)
    |> joinAll("")
    |> Ashes.Text.length

Ashes.IO.print(s("z") + " " + s3("w") + " " + joinAll("")(sl("v")) + " " + runAll("a")(s0) + "|" + runAll("a")(s1) + "|" + runAll("a")(s2) + "|" + Ashes.Text.fromInt(countLen(sBig)(0)) + " " + Ashes.Text.fromInt(noise))
