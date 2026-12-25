// A list made in the first call of an async loop, as its first, middle and last argument, as the only
// one, beside a second list, in a loop called by another loop's round, and in a loop given up while it
// waits: the loop reads it after its first await.
// expect: 23|n1,n2,n3,noise1,noise2,;|n1,n2,noise1,noise2,;|noise1,noise2,|n1,noise1,noise1,noise2,|13|3|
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

let show t =
    Ashes.IO.write(match Ashes.Task.run(t) with
        | Ok(m) -> m + "|"
        | Error(m) -> "Error " + m)

let atEnd =
    (let recursive loop i names =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    names
                    |> joined
                    |> Ashes.Text.byteLength
                else loop(i - 1)("n" + Ashes.Text.fromInt(i) :: names)
    in
        []
        |> fill(2)
        |> loop(3)
        |> Ashes.Text.fromInt)
    |> async
    |> show

let inMiddle =
    (let recursive loop i names sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> sum
            | Ok(_) ->
                if i == 0
                then joined(names) + sum
                else loop(i - 1)("n" + Ashes.Text.fromInt(i) :: names)(";")
    in
        loop(3)(fill(2)([]))(""))
    |> async
    |> show

let atStart =
    (let recursive loop names i sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> sum
            | Ok(_) ->
                if i == 0
                then joined(names) + sum
                else loop("n" + Ashes.Text.fromInt(i) :: names)(i - 1)(";")
    in
        loop(fill(2)([]))(2)(""))
    |> async
    |> show

let alone =
    (let recursive loop names =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> ""
            | Ok(_) ->
                match names with
                    | [] -> ""
                    | x :: rest ->
                        let more = await Ashes.Task.sleep(0)
                        in x + "," + joined(rest)
    in
        []
        |> fill(2)
        |> loop)
    |> async
    |> show

let beside =
    (let recursive loop i left right =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> ""
            | Ok(_) ->
                if i == 0
                then joined(left) + joined(right)
                else loop(i - 1)("n" + Ashes.Text.fromInt(i) :: left)(right)
    in
        []
        |> fill(2)
        |> loop(1)(fill(1)([])))
    |> async
    |> show

let nested =
    (let recursive inner names =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                match names with
                    | [] -> 0
                    | x :: _ -> Ashes.Text.byteLength(x)
    in
        let recursive outer j sum =
            match await Ashes.Task.sleep(0) with
                | Error(_) -> 0
                | Ok(_) ->
                    if j == 0
                    then sum
                    else
                        let n =
                            []
                            |> fill(j)
                            |> inner
                        in outer(j - 1)(sum + n)
        in
            1
            |> outer(2)
            |> Ashes.Text.fromInt)
    |> async
    |> show

let slow n =
    async(let recursive loop i names =
        match await Ashes.Task.sleep(20) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    names
                    |> joined
                    |> Ashes.Text.byteLength
                else loop(i - 1)("n" + Ashes.Text.fromInt(i) :: names)
    in
        []
        |> fill(n)
        |> loop(9))

let quick =
    async(match await Ashes.Task.sleep(30) with
        | Error(_) -> 0
        | Ok(_) -> 3)

Ashes.IO.write(match [slow(3), quick]
|> Ashes.Task.race
|> Ashes.Task.run with
    | Ok(n) -> Ashes.Text.fromInt(n) + "|"
    | Error(m) -> m)
