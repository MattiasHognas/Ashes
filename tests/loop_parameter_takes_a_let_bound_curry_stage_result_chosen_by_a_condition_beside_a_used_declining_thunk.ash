// expect: used! z202:1000 z202:1000 z202:1000 p8:1000
// A curry stage closure over a record a let owns, handed to the next iteration only on every
// third iteration (`pick(n - 1)(if n % 3 == 0 then f else best)`), the parameter handed on as it
// is otherwise: the closure that reaches the exit still reads its record.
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

let recursive pick n best =
    if n == 0
    then best
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                pick(n - 1)(if n % 3 == 0
                then f
                else best)

let run k =
    (let h =
        100
        |> fresh
        |> rtOf
        |> emitAdd("z")
        |> pick(k)
    in
        let junk = churn(1000)([])
        in
            h(1) + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(100000))
