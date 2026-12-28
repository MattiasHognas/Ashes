// expect: noneeheld0 2893 10167noneheld
// A match arm binds the closure it returns, over a matched string, to a name first; the other arm
// returns a closure capturing nothing, a call's closure or a parameter. Called at once, 1,000 times
// in a loop, and after 1,000 further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    if n == 0
    then None
    else
        []
        |> build(n)
        |> joinAll("t")
        |> Some

let dflt (s: Str) =
    given (u: Unit) -> s

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let viaLet (n: Int) =
    match mk(n) with
        | Some(c) ->
            let k =
                given (u: Unit) -> c + "!"
            in k
        | None ->
            given (u: Unit) -> "none"

let viaLetNum (n: Int) =
    match mk(n) with
        | Some(c) ->
            let k =
                given (u: Unit) -> c + "!"
            in k
        | None ->
            given (u: Unit) -> Ashes.Text.fromInt(n)

let viaCall (n: Int) =
    match mk(n) with
        | Some(c) ->
            given (u: Unit) -> c + "?"
        | None -> dflt("e")

let viaParam (g: Unit -> Str) (n: Int) =
    match mk(n) with
        | Some(c) ->
            given (u: Unit) -> c + "#"
        | None -> g

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + first(viaLet(i % 2)) + first(viaLetNum(i % 3)) + first(viaCall(i % 2)) + first(viaParam(dflt("g"))(i % 2)))

let held = dflt("held")

let a = viaLet(0)

let b = viaCall(0)

let c = viaParam(held)(0)

let d = viaLetNum(0)

let count = noise(1000)

a(Unit) + b(Unit) + c(Unit) + d(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(1000)(0)) + a(Unit) + held(Unit) |> Ashes.IO.print
