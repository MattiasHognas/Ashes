// expect: 5 4 | 1000
// A curried call borrows a record of foreign handles returned by another call
// (`emitFromInt(name)(rtOf(runtime))(true)`), and the callee calls through an external, so its account
// of what its result reaches is incomplete; the whole call's result is a foreign handle, a type no part
// of the record fits in, so the caller releases the record once that result is settled. The bindings
// are read after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

external type Handle
external handleOf(Str) -> Handle = "strlen"

type Rt =
    | fromFn: Handle
    | cmpFn: Handle

type Cx =
    | name: Str
    | runtime: Maybe(Rt)

type Kind =
    | FromInt(Int, Int)
    | Compare(Int, Int, Int)
    | Other(Int)

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let buildCall (fn: Handle) (arguments: List(Handle)) (name: Str) = handleOf(name)

let lookup (key: Int) (env: List((Int, Handle))) =
    match env with
        | (_, value) :: _ -> value
        | [] -> handleOf("zero")

let bind (target: Int) (value: Handle) (env: List((Int, Handle))) = (target, value) :: env

let emitFromInt (prefix: Str) (runtime: Rt) (managed: Bool) value =
    (let out = handleOf(prefix)
    in
        Unit
        |> (given (_) -> buildCall(runtime.fromFn)([value, out])(""))
        |> (given (_) -> out))

let emitCompare (prefix: Str) (runtime: Rt) left right = buildCall(runtime.cmpFn)([left, right])(prefix)

let codegenKind cx kind state =
    match state with
        | (env, terminated) ->
            match cx with
                | Cx { name = name, runtime = runtime } ->
                    match kind with
                        | FromInt(target, value) ->
                            (bind(target)(env
                            |> lookup(value)
                            |> emitFromInt(name)(rtOf(runtime))(true))(env), terminated)
                        | Compare(target, left, right) ->
                            (bind(target)(env
                            |> lookup(right)
                            |> emitCompare(name)(rtOf(runtime))(lookup(left)(env)))(env), terminated)
                        | Other(_v) -> (env, terminated)

let recursive codegenAll cx kinds state =
    match kinds with
        | [] -> state
        | kind :: rest ->
            state
            |> codegenKind(cx)(kind)
            |> codegenAll(cx)(rest)

let recursive count (env: List((Int, Handle))) (n: Int) =
    match env with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let cx = Cx(name = "module", runtime = Some(Rt(fromFn = handleOf("from"), cmpFn = handleOf("compare"))))

match codegenAll(cx)([FromInt(1)(0), FromInt(2)(0), Compare(3)(1)(2), Other(4), FromInt(5)(3)])(([], false)) with
    | (env, _) ->
        let noise = churn(1000)([])
        in
            Ashes.IO.print(Ashes.Text.fromInt(0
            |> usedThunk
            |> Ashes.Text.length) + " " + Ashes.Text.fromInt(count(env)(0)) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
