// expect-compile-error: ASH007
import Ashes.IO
import Ashes.IO.File
let twice x =
    match Ashes.IO.File.close(x) with
        | Ok(_) ->
            if 1 == 1
            then Ashes.IO.File.close(x)
            else Ok(Unit)
        | Error(m) -> Error(m)

match Ashes.IO.File.open("/etc/hostname") with
    | Error(m) -> Ashes.IO.print(m)
    | Ok(f) ->
        let a = twice(f)
        in Ashes.IO.print("twice")
