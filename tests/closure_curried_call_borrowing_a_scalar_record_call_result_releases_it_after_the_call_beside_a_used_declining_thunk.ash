// expect: 5 m4=9 m3=7 m2=5 m1=3 | 1000
// A curried call borrows a record of scalars returned by another call (`emitAdd(name)(rtOf(runtime))`)
// inside a nested match: no owned slot keeps the record, and the curry stage keeps it only in an arena
// environment, so the caller releases it once the call's result is settled. The result is read after
// 1,000 further allocations.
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

type Inst =
    | Add(Int)
    | Other(Int)

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + "=" + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let codegenKind cx inst =
    match cx with
        | Cx { name = name, runtime = runtime } ->
            match inst with
                | Add(value) ->
                    value |> emitAdd(name)(rtOf(runtime))
                | Other(_v) -> name

let recursive modules n acc =
    if n == 0
    then acc
    else
        let cx = Cx(name = "m" + Ashes.Text.fromInt(n), runtime = Some(Rt(cmpFn = n, width = 1)))
        in modules(n - 1)(codegenKind(cx)(Add(n)) :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let emitted =
    []
    |> modules(4)
    |> Ashes.Collection.List.reverse

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + Ashes.Text.join(" ")(emitted) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
