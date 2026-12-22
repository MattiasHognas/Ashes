// A Map.foldLeft result (its accumulator or a fresh copy holding a map field) is captured by a
// closure, beside an unused declining helper; the closure runs after 1,000 further allocations.
// expect: m5 3 t5
type Ctx =
    | names: List(Str)
    | byName: MapTree(Str, Str)

let thunk f x =
    given (_u) -> f(x)

let step (context: Ctx) (name: Str) (value: Str) =
    if value == ""
    then context
    else context with names = name :: context.names, byName = Ashes.Collection.Map.setStr(name)(value)(context.byName)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let describe (i: Int) =
    (let map =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setStr("m" + Ashes.Text.fromInt(i))("t" + Ashes.Text.fromInt(i))
        |> Ashes.Collection.Map.setStr("e")("")
        |> Ashes.Collection.Map.setStr("n")("o")
        |> Ashes.Collection.Map.setStr("o")("p")
    in
        let context = Ashes.Collection.Map.foldLeft(step)(Ctx(names = [], byName = Ashes.Collection.Map.empty))(map)
        in
            given (key) ->
                match Ashes.Collection.Map.getStr(key)(context.byName) with
                    | Some(value) ->
                        key + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(context.names)) + " " + value
                    | None -> "missing")

let reader = describe(5)

let _churned = churn(1000)([])

"m5"
|> reader
|> Ashes.IO.print
