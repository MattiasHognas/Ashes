// expect: used! z201:1000 y4:1000 z207:1000 y8:1000
// A function whose let chooses between two curry stage calls held in tuples: the stage
// argument of the taken branch is released at the function's end, after the closure is called
// past further allocations.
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

let hold (st: (Int -> Str, Int)) = st

let run k =
    (let p =
        if k % 2 == 0
        then
            hold((100 + k
            |> fresh
            |> rtOf
            |> emitAdd("z"), k))
        else
            hold((k
            |> fresh
            |> rtOf
            |> emitAdd("y"), 1))
    in
        let junk = churn(1000)([])
        in
            match p with
                | (g, c) ->
                    g(c) + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3))
