// expect: used! 21380
// The same loop beside a used declining helper, called once, its result printed first.
// A loop over a list of variants (a list arena placement declines) threads an optional setup it
// computes on the first fact that needs it; the setup holds lists, and the results keep the
// setup's own list, read after 1,000 further allocations. The optional is counted beside the
// arena list, which cannot receive it, so each setup is released once the results are.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Ty =
    | TInt
    | TList(Ty)

type Setup =
    | NoLoop
    | Loop(List(Int), List(Bool))

let recursive flags (count: Int) =
    if count == 0
    then []
    else false :: flags(count - 1)

let setupOf (n: Int) =
    if n < 0
    then NoLoop
    else
        n % 4
        |> flags
        |> Loop([n, n + 1, n + 2])

let setupFor (known: Maybe(Setup)) (n: Int) =
    match known with
        | Some(setup) -> setup
        | None -> setupOf(n)

let ownOf (setup: Setup) =
    match setup with
        | NoLoop -> []
        | Loop(own, _cuts) -> own

let recursive unnamedOf (facts: List(Ty)) (known: Maybe(Setup)) (n: Int) =
    match facts with
        | [] -> []
        | fact :: rest ->
            match fact with
                | TList(_) ->
                    let setup = setupFor(known)(n)
                    in ownOf(setup) :: unnamedOf(rest)(Some(setup))(n)
                | TInt -> unnamedOf(rest)(known)(n)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive sumAll (acc: Int) (xs: List(List(Int))) =
    match xs with
        | [] -> acc
        | x :: rest ->
            sumAll(acc + Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(x))(rest)

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let kept = unnamedOf([TInt, TList(TInt), TInt, TList(TList(TInt))])(None)(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + sumAll(0)(kept))

0
|> drive(20)
|> Ashes.IO.print
