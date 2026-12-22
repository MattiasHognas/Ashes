// expect: 5 5055
// A curried call borrows a record of scalars returned by another call (`emit(apply)(rtOf(runtime))(2)`)
// and the callee applies a function it cannot name, so its account of what its result reaches is
// incomplete; the whole call's result is an Int, which holds nothing, so the caller releases the record
// once that result is settled. The callee reads the record after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Rt =
    | cmpFn: Int
    | width: Int

type Cx =
    | name: Str
    | runtime: Maybe(Rt)

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive total (items: List(Int)) acc =
    match items with
        | [] -> acc
        | head :: rest -> total(rest)(acc + head)

let emit (apply: Int -> Int) (runtime: Rt) (scale: Int) value =
    (let noise = churn(1000)([])
    in apply(runtime.cmpFn * scale + value + runtime.width + Ashes.Collection.List.length(noise)))

let codegenKind apply cx value =
    match cx with
        | Cx { name = _name, runtime = runtime } ->
            if value > 100
            then value
            else
                value |> emit(apply)(rtOf(runtime))(2)

let recursive modules n acc =
    if n == 0
    then acc
    else
        let cx = Cx(name = "m" + Ashes.Text.fromInt(n), runtime = Some(Rt(cmpFn = n, width = 1)))
        in
            modules(n - 1)(codegenKind(given (x) -> x + 1)(cx)(n) :: acc)

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + Ashes.Text.fromInt(total(modules(5)([]))(0)))
