// expect: 20000 60000 1000
// A map of foreign handles carried in a (map, flag) state through an instruction loop, one
// insertion per step: each insertion rebuilds only the path it walks. A handle is a foreign word
// that holds no closure, so no call on the way takes the map for something a closure in its result
// might keep, and the map is never copied whole into the arena and back. 20,000 insertions; the
// handles are read back after 1,000 further allocations.
import Ashes.Collection.Map
import Ashes.Collection.Map.MapTree
external type Handle
external handleOf(Str) -> Handle = "strlen"
external widthOf(Handle) -> Int = "labs@libc.so.6"

type Instr =
    | Bind(Int)
    | Skip(Int)

let bindTemp (target: Int) (value: Handle) (tempEnv: MapTree(Int, Handle)) = Map.setInt(target)(value)(tempEnv)

let step (c: Handle) kind state =
    match state with
        | (tempEnv, terminated) ->
            match kind with
                | Bind(target) -> (bindTemp(target)(c)(tempEnv), terminated)
                | Skip(_) -> (tempEnv, terminated)

let recursive run (c: Handle) instructions state =
    match instructions with
        | [] -> state
        | kind :: rest ->
            state
            |> step(c)(kind)
            |> run(c)(rest)

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(Bind(n) :: acc)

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
