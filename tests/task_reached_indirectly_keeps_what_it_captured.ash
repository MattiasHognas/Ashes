// A task that reaches `spawn` without a `let` naming it still keeps what it captured: as a function's
// parameter, taken out of a list, run by `all`, or a scope spawned twice. Each spawned copy takes
// references of its own, and the frame the binding holds gives them back at the binding's scope end.
// expect: param|noise1,noise2,|param|noise1,noise2,|1;list|noise1,|list|noise1,|2;all|noise1,noise2,|all|noise1,noise2,|3;scope|noise1,|scope|noise1,|4;
import Ashes.IO
import Ashes.Task
import Ashes.Text
let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let got h =
    match h with
        | Ok(n) -> n
        | Error(_) -> 1000

let run t =
    Ashes.IO.write(match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n) + ";"
        | Error(_) -> "error;")

let rest n =
    async(match await Ashes.Task.sleep(40) with
        | Error(_) -> 0
        | Ok(_) -> n)

// The task arrives through a function's parameter: the function spawns it twice and gives nothing
// back, so the parameter's frame is the one that must hand its captures over.
let spawn_pair t =
    (let _a = Ashes.Task.spawn(t)
    in
        let _b = Ashes.Task.spawn(t)
        in Unit)

let through_a_parameter =
    (let names = fill(2)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> Unit
                | Ok(_) -> Ashes.IO.write("param|" + joined(names) + "|"))
        in
            let _u = spawn_pair(t)
            in
                let r = await rest(1)
                in got(r))
    |> async
    |> run

// The task is taken out of a list by a match pattern, then spawned twice.
let out_of_a_list =
    (let names = fill(1)([])
    in
        let ts =
            [async(match await Ashes.Task.sleep(5) with
                | Error(_) -> Unit
                | Ok(_) -> Ashes.IO.write("list|" + joined(names) + "|"))]
        in
            match ts with
                | t :: _ ->
                    let _a = Ashes.Task.spawn(t)
                    in
                        let _b = Ashes.Task.spawn(t)
                        in
                            let r = await rest(2)
                            in got(r)
                | [] -> 0)
    |> async
    |> run

// The task is spawned and also run by `all`: the copy and the run each take what they captured.
let spawned_and_run_by_all =
    (let names = fill(2)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> Unit
                | Ok(_) -> Ashes.IO.write("all|" + joined(names) + "|"))
        in
            let _a = Ashes.Task.spawn(t)
            in
                let r = await Ashes.Task.all([t])
                in
                    let _w = await rest(0)
                    in
                        match r with
                            | Ok(_) -> 3
                            | Error(_) -> 0)
    |> async
    |> run

// A scope holding a spawned child is itself spawned twice: each copy of the scope runs its child.
// The names the scope's body uses are bound before the scope is built, so the task that becomes the
// scope carries its own reference to them and each spawned copy detaches one of its own.
let scope_spawned_twice =
    (let names = fill(1)([])
    in
        async(
            let s =
                (match await Ashes.Task.fork(Ashes.Task.sleep(10)) with
                    | Error(_) -> Unit
                    | Ok(_) -> Ashes.IO.write("scope|" + joined(names) + "|"))
                |> async
                |> Ashes.Task.scope
            in
                let _a = Ashes.Task.spawn(s)
                in
                    let _b = Ashes.Task.spawn(s)
                    in
                        let _w = await Ashes.Task.sleep(60)
                        in 4
        )) |> run
