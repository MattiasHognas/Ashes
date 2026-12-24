// expect: 1|2|1|2|closed|closed
// Only one branch runs, so what one of them consumes is still there for the other.
import Ashes.IO
import Ashes.IO.File
import Ashes.Task
import Ashes.Text
let double (n: Int) = async(n * 2)

let joinedByIf first =
    async(let a =
        await Ashes.Task.fork(double(1))
    in
        let b =
            await Ashes.Task.fork(double(20))
        in
            match (a, b) with
                | (Ok(one), Ok(two)) ->
                    if first
                    then
                        let x = await Ashes.Task.join(one)
                        in
                            let y = await Ashes.Task.join(two)
                            in 1
                    else
                        let y = await Ashes.Task.join(two)
                        in
                            let x = await Ashes.Task.join(one)
                            in 2
                | _ -> 0)

let joinedByMatch choice =
    async(let a =
        await Ashes.Task.fork(double(1))
    in
        let b =
            await Ashes.Task.fork(double(20))
        in
            match (a, b) with
                | (Ok(one), Ok(two)) ->
                    match choice with
                        | 0 ->
                            let x = await Ashes.Task.join(one)
                            in
                                let y = await Ashes.Task.join(two)
                                in 1
                        | _ ->
                            let y = await Ashes.Task.join(two)
                            in
                                let x = await Ashes.Task.join(one)
                                in 2
                | _ -> 0)

let ran task =
    match Ashes.Task.run(task) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(_) -> "error"

let closing twice =
    match Ashes.IO.File.writeText("resource-branches.txt")("x") with
        | Error(message) -> message
        | Ok(_) ->
            match Ashes.IO.File.open("resource-branches.txt") with
                | Error(message) -> message
                | Ok(file) ->
                    let closed =
                        if twice
                        then
                            match Ashes.IO.File.readChunk(file)(1) with
                                | Error(_) -> Ashes.IO.File.close(file)
                                | Ok(_) -> Ashes.IO.File.close(file)
                        else Ashes.IO.File.close(file)
                    in
                        match closed with
                            | Ok(_) -> "closed"
                            | Error(message) -> message

Ashes.IO.print(ran(joinedByIf(true)) + "|" + ran(joinedByIf(false)) + "|" + ran(joinedByMatch(0)) + "|" + ran(joinedByMatch(1)) + "|" + closing(true) + "|" + closing(false))
