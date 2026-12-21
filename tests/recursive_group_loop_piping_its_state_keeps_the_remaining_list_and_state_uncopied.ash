// expect: 40000 60000 1000
// An instruction loop written as a recursive group: `run` pipes its state through a step and
// back into itself, `known` rebinds the state and calls `run`. While the group is being lowered
// the type of a call's result is not known yet; that is no evidence of a closure in the result,
// so neither the list still to walk nor the state with its map of foreign handles is copied into
// the arena at a step. 40,000 steps; the handles are read back after 1,000 further allocations.
import Ashes.Collection.Map
import Ashes.Collection.Map.MapTree
external type Handle
external handleOf(Str) -> Handle = "strlen"
external widthOf(Handle) -> Int = "labs@libc.so.6"

type Instr =
    | Bind(Int)
    | Call(Int)

let bindTemp (target: Int) (value: Handle) (tempEnv: MapTree(Int, Handle)) = Map.setInt(target)(value)(tempEnv)

let step (c: Handle) kind state =
    match state with
        | (tempEnv, terminated) ->
            match kind with
                | Bind(target) -> (bindTemp(target + 100000)(c)(tempEnv), terminated)
                | Call(_) -> (tempEnv, terminated)

let recursive run (c: Handle) instructions state =
    match instructions with
        | [] -> state
        | Call(target) :: rest -> state |> known(c)(target)(rest)
        | kind :: rest ->
            state
            |> step(c)(kind)
            |> run(c)(rest)
and known (c: Handle) target rest state =
    match state with
        | (tempEnv, _terminated) ->
            if target < 0
            then state
            else run(c)(rest)((bindTemp(target)(c)(tempEnv), false))

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(Call(n) :: Bind(n) :: acc)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Text.length("x" + Ashes.Text.fromInt(n)) - Ashes.Text.length(Ashes.Text.fromInt(n)))

let recursive widths (n: Int) (env: MapTree(Int, Handle)) (acc: Int) =
    if n == 0
    then acc
    else
        match Map.getInt(n)(env) with
            | Some(found) -> widths(n - 1)(env)(acc + widthOf(found))
            | None -> widths(n - 1)(env)(acc - 1000000)

let report state =
    match state with
        | (tempEnv, _) ->
            let churned = churn(1000)(0)
            in
                Ashes.Text.fromInt(Map.size(tempEnv)) + " " + Ashes.Text.fromInt(widths(20000)(tempEnv)(0)) + " " + Ashes.Text.fromInt(churned)

(Map.empty, false)
|> run(handleOf("abc"))(build(20000)([]))
|> report
|> Ashes.IO.print
