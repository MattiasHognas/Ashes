// expect-compile-error: ASH008
import Ashes.IO
import Ashes.Task
let double (n: Int) = async(n * 2)

let joined first =
    async(match await Ashes.Task.fork(double(1)) with
        | Error(_) -> 0
        | Ok(handle_) ->
            let early =
                if first
                then
                    let x = await Ashes.Task.join(handle_)
                    in 1
                else 2
            in
                let late = await Ashes.Task.join(handle_)
                in early)

Ashes.IO.print("not reached")
