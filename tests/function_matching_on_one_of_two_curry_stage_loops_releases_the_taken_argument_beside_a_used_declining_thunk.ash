// expect: used! z202:1000 y16:1002 z202:1002 p8:1004 p8:101000
// A function whose match scrutinee hands one of two curry stage calls over a call result to a
// loop: no let owns the stage argument, so the function releases the one its taken branch
// stored once its string result is computed.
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

let recursive pick n (st: (Int -> Str, Int)) =
    if n == 0
    then st
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                match st with
                    | (best, k) ->
                        pick(n - 1)((if n % 3 == 0
                        then f
                        else best, k + 1))

let run k =
    match if k % 2 == 0
    then
        pick(k)((100
        |> fresh
        |> rtOf
        |> emitAdd("z"), 0))
    else
        pick(k)((7
        |> fresh
        |> rtOf
        |> emitAdd("y"), 1)) with
        | (g, count) ->
            let junk = churn(1000)([])
            in g(1) + ":" + Ashes.Text.fromInt(count + Ashes.Collection.List.length(junk))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(100000))
