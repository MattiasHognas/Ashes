// expect: used! 8910 z18 z7 1000
// A function whose result is a curry stage over a counted call result, its closure called
// through an unknown function or kept: the stage reads an arena copy of the argument, and the
// counted original is released at once.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let fresh n = Some(Rt(cmpFn = n, width = n + 1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let nameOf g = g(1)(2)

let stageOf u =
    if u % 2 == 0
    then
        u
        |> fresh
        |> rtOf
        |> emitAdd("q")
    else
        u + 1
        |> fresh
        |> rtOf
        |> emitAdd("z")

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(nameOf(given (u) ->
            u + n
            |> fresh
            |> rtOf
            |> emitAdd("p"))) + Ashes.Text.byteLength(stageOf(n)(3)))

let kept = stageOf(7)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(loop(1000)(0)) + " " + kept(1) + " " + nameOf(stageOf) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
