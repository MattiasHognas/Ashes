// A task a name uses after its spawn: spawned twice, spawned and awaited, spawned and forked, spawned
// twice a round of an async loop, awaited or forked before the spawn (which then starts nothing). Each
// run has references of its own to what the task captured.
// expect: noise1,noise2,|noise1,noise2,|2;noise1,|noise1,|7;noise1,|noise1,|7;n2,n2,noise1,|n2,n2,noise1,|n2,noise1,|n2,noise1,|4;noise1,|7;noise1,|7;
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

let twice n =
    (let names = fill(n)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> Unit
                | Ok(_) -> Ashes.IO.write(joined(names) + "|"))
        in
            let _a = Ashes.Task.spawn(t)
            in
                let _b = Ashes.Task.spawn(t)
                in n)

let first =
    (let n = twice(2)
    in
        let r = await rest(n)
        in got(r))
    |> async
    |> run

let second =
    (let names = fill(1)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> 0
                | Ok(_) ->
                    let _p = Ashes.IO.write(joined(names) + "|")
                    in
                        names
                        |> joined
                        |> Ashes.Text.byteLength)
        in
            let _a = Ashes.Task.spawn(t)
            in
                let r = await t
                in
                    let _w = await rest(0)
                    in got(r))
    |> async
    |> run

let third =
    (let names = fill(1)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> 0
                | Ok(_) ->
                    let _p = Ashes.IO.write(joined(names) + "|")
                    in
                        names
                        |> joined
                        |> Ashes.Text.byteLength)
        in
            let _a = Ashes.Task.spawn(t)
            in
                match await Ashes.Task.fork(t) with
                    | Error(_) -> 0
                    | Ok(h) ->
                        let r = await Ashes.Task.join(h)
                        in
                            let _w = await rest(0)
                            in got(r))
    |> async
    |> run

let fourth =
    (let recursive loop i names =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let r = await rest(4)
                    in got(r)
                else
                    let t =
                        async(match await Ashes.Task.sleep(i * 10 - 5) with
                            | Error(_) -> Unit
                            | Ok(_) -> Ashes.IO.write(joined(names) + "|"))
                    in
                        let _a = Ashes.Task.spawn(t)
                        in
                            let _b = Ashes.Task.spawn(t)
                            in loop(i - 1)("n" + Ashes.Text.fromInt(i) :: names)
    in loop(2)("n2" :: fill(1)([])))
    |> async
    |> run

let fifth =
    (let names = fill(1)([])
    in
        let t =
            async(match await Ashes.Task.sleep(5) with
                | Error(_) -> 0
                | Ok(_) ->
                    let _p = Ashes.IO.write(joined(names) + "|")
                    in
                        names
                        |> joined
                        |> Ashes.Text.byteLength)
        in
            let r = await t
            in
                let _a = Ashes.Task.spawn(t)
                in
                    let _w = await rest(0)
                    in got(r))
    |> async
    |> run

(let names = fill(1)([])
in
    let t =
        async(match await Ashes.Task.sleep(5) with
            | Error(_) -> 0
            | Ok(_) ->
                let _p = Ashes.IO.write(joined(names) + "|")
                in
                    names
                    |> joined
                    |> Ashes.Text.byteLength)
    in
        match await Ashes.Task.fork(t) with
            | Error(_) -> 0
            | Ok(h) ->
                let _a = Ashes.Task.spawn(t)
                in
                    let r = await Ashes.Task.join(h)
                    in
                        let _w = await rest(0)
                        in got(r))
|> async
|> run
